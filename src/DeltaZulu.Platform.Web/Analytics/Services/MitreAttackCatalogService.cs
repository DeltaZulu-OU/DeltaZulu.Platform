using DeltaZulu.Platform.Data.DuckDb.Analytics;
using DeltaZulu.Platform.Data.DuckDb;

namespace DeltaZulu.Platform.Web.Analytics.Services;

public sealed class MitreAttackCatalogService
{
    public const string DefaultVersion = "v19.1";

    private readonly DuckDbMitreCatalogReader _reader;

    public MitreAttackCatalogService(DuckDbConnectionFactory connectionFactory)
    {
        _reader = new DuckDbMitreCatalogReader(connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory)));
    }

    public async Task<MitreAttackCatalogSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var techniques = await SearchTechniquesAsync(null, 500, cancellationToken);
        return new MitreAttackCatalogSnapshot(DefaultVersion, techniques);
    }

    public Task<IReadOnlyList<MitreAttackTechniqueOption>> SearchTechniquesAsync(
        string? searchText,
        int limit = 25,
        CancellationToken cancellationToken = default)
    {
        var query = (searchText ?? string.Empty).Trim();
        var safeLimit = Math.Clamp(limit, 1, 500);
        var rows = _reader.Search(query, safeLimit, cancellationToken);
        if (rows is not null)
        {
            return Task.FromResult<IReadOnlyList<MitreAttackTechniqueOption>>(rows.Select(static row =>
                new MitreAttackTechniqueOption(row.TechniqueId, row.Name, row.TacticNames, row.Version)).ToArray());
        }

        return Task.FromResult<IReadOnlyList<MitreAttackTechniqueOption>>(FallbackTechniques
            .Where(t => string.IsNullOrWhiteSpace(query)
                || t.TechniqueId.Contains(query, StringComparison.OrdinalIgnoreCase)
                || t.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || t.TacticNames.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Take(safeLimit)
            .ToArray());
    }

    private static readonly MitreAttackTechniqueOption[] FallbackTechniques =
    [
        new("T1059", "Command and Scripting Interpreter", "Execution", DefaultVersion),
        new("T1059.001", "PowerShell", "Execution", DefaultVersion),
        new("T1059.003", "Windows Command Shell", "Execution", DefaultVersion),
        new("T1105", "Ingress Tool Transfer", "Command and Control", DefaultVersion),
        new("T1548", "Abuse Elevation Control Mechanism", "Privilege Escalation, Defense Evasion", DefaultVersion),
        new("T1548.002", "Bypass User Account Control", "Privilege Escalation, Defense Evasion", DefaultVersion),
    ];
}

public sealed record MitreAttackCatalogSnapshot(string Version, IReadOnlyList<MitreAttackTechniqueOption> Techniques);

public sealed record MitreAttackTechniqueOption(string TechniqueId, string Name, string TacticNames, string Version)
{
    public string DisplayName => $"{TechniqueId} — {Name}";
    public string StoredValue => TechniqueId;
}
