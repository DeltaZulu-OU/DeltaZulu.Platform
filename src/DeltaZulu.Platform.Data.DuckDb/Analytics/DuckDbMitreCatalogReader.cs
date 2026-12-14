using Dapper;
using DuckDB.NET.Data;

namespace DeltaZulu.Platform.Data.DuckDb.Analytics;

/// <summary>Reads the supported local ATT&amp;CK catalogue shapes.</summary>
public sealed class DuckDbMitreCatalogReader(DuckDbConnectionFactory factory)
{
    public IReadOnlyList<MitreCatalogRow>? Search(string query, int limit, CancellationToken cancellationToken = default)
    {
        using var lease = factory.AcquireConnection();
        foreach (var sql in CandidateQueries())
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return lease.Connection.Query<MitreCatalogRow>(sql,
                    new { Query = $"%{query}%", Limit = limit }).ToArray();
            }
            catch (DuckDBException)
            {
                // A local imported catalogue may use another known table shape.
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return null;
    }

    private static IEnumerable<string> CandidateQueries()
    {
        const string Project = "technique_id AS TechniqueId, technique_name AS Name, coalesce(tactic_names, '') AS TacticNames, coalesce(version, 'v19.1') AS Version";
        yield return $"SELECT {Project} FROM attack.enterprise_techniques WHERE technique_id ILIKE $Query OR technique_name ILIKE $Query OR tactic_names ILIKE $Query ORDER BY technique_id LIMIT $Limit";
        yield return $"SELECT {Project} FROM mitre_attack.enterprise_techniques WHERE technique_id ILIKE $Query OR technique_name ILIKE $Query OR tactic_names ILIKE $Query ORDER BY technique_id LIMIT $Limit";
        yield return """
            SELECT t.id AS TechniqueId,
                   t.name AS Name,
                   coalesce(string_agg(DISTINCT ta.name, ', '), '') AS TacticNames,
                   coalesce(max(t.version), 'v19.1') AS Version
            FROM attack.techniques t
            LEFT JOIN attack.technique_tactics tt ON tt.technique_id = t.id
            LEFT JOIN attack.tactics ta ON ta.id = tt.tactic_id
            WHERE t.id ILIKE $Query OR t.name ILIKE $Query OR ta.name ILIKE $Query
            GROUP BY t.id, t.name
            ORDER BY t.id
            LIMIT $Limit
            """;
    }

}

public sealed record MitreCatalogRow(string TechniqueId, string Name, string TacticNames, string Version);
