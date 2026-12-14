using Dapper;
using System.Data;
using DeltaZulu.Platform.Data.DuckDb.Sql;
using DeltaZulu.Platform.Domain.Analytics.Schema;

namespace DeltaZulu.Platform.Data.DuckDb.DuckDb;

/// <summary>
/// Records applied schema-object fingerprints into internal.SchemaProvenance.
/// This component records the current state only; it does not classify or block drift.
/// </summary>
public sealed class SchemaProvenanceRecorder
{
    public const string DefaultCatalogVersion = "phase-1b";
    public const string ProvenanceTable = "internal.SchemaProvenance";

    private const string DeleteSql =
        $"""
        DELETE FROM {ProvenanceTable}
        WHERE ObjectName = $ObjectName
        """;

    private const string InsertSql =
        $"""
        INSERT INTO {ProvenanceTable}
            (ObjectName, ObjectKind, SchemaHash, CatalogVersion, AppliedAt)
        VALUES
            ($ObjectName, $ObjectKind, $SchemaHash, $CatalogVersion, current_timestamp)
        """;

    private const string SelectSql =
        """
        SELECT
            ObjectName AS ObjectName,
            ObjectKind AS ObjectKind,
            SchemaHash AS SchemaHash,
            CatalogVersion AS CatalogVersion
        FROM internal.SchemaProvenance
        ORDER BY ObjectName
        """;

    private readonly DuckDbConnectionFactory _connectionFactory;
    private readonly SchemaEmitter _schemaEmitter;

    public SchemaProvenanceRecorder(
        DuckDbConnectionFactory connectionFactory,
        SchemaEmitter? schemaEmitter = null)
    {
        _connectionFactory = connectionFactory;
        _schemaEmitter = schemaEmitter ?? new SchemaEmitter();
    }

    public IReadOnlyList<SchemaObjectFingerprint> RecordAppliedSchemaProvenance(
        IEnumerable<RawTableDef> rawTables,
        IEnumerable<InternalTableDef> internalTables,
        IEnumerable<ParserViewDef> parserViews,
        IEnumerable<CanonicalViewDef> canonicalViews,
        string catalogVersion = DefaultCatalogVersion,
        IEnumerable<InternalViewDef>? internalViews = null)
    {
        ArgumentNullException.ThrowIfNull(rawTables);
        ArgumentNullException.ThrowIfNull(internalTables);
        ArgumentNullException.ThrowIfNull(parserViews);
        ArgumentNullException.ThrowIfNull(canonicalViews);
        ArgumentException.ThrowIfNullOrWhiteSpace(catalogVersion);

        var fingerprints = BuildFingerprints(rawTables, internalTables, parserViews, canonicalViews, internalViews);

        using var lease = _connectionFactory.AcquireConnection();
        var conn = lease.Connection;
        using var tx = conn.BeginTransaction();

        WriteFingerprints(conn, tx, fingerprints, catalogVersion);
        tx.Commit();
        return fingerprints;
    }

    internal static void WriteFingerprints(IDbConnection conn, IDbTransaction tx,
        IEnumerable<SchemaObjectFingerprint> fingerprints, string catalogVersion)
    {
        foreach (var fingerprint in fingerprints)
        {
            var parameters = new {
                fingerprint.ObjectName,
                fingerprint.ObjectKind,
                fingerprint.SchemaHash,
                CatalogVersion = catalogVersion
            };

            conn.Execute(DeleteSql, parameters, tx);
            conn.Execute(InsertSql, parameters, tx);
        }

    }

    public IReadOnlyList<SchemaProvenanceRow> ReadRecordedProvenance()
    {
        using var lease = _connectionFactory.AcquireConnection();
        var conn = lease.Connection;
        return conn.Query<SchemaProvenanceRow>(SelectSql).AsList();
    }

    internal IReadOnlyList<SchemaObjectFingerprint> BuildFingerprints(
        IEnumerable<RawTableDef> rawTables,
        IEnumerable<InternalTableDef> internalTables,
        IEnumerable<ParserViewDef> parserViews,
        IEnumerable<CanonicalViewDef> canonicalViews,
        IEnumerable<InternalViewDef>? internalViews = null)
    {
        var fingerprints = new List<SchemaObjectFingerprint>();

        foreach (var table in rawTables)
        {
            fingerprints.Add(SchemaFingerprint.FromRawTable(table));
        }

        foreach (var table in internalTables)
        {
            fingerprints.Add(SchemaFingerprint.FromInternalTable(table));
        }

        foreach (var view in parserViews)
        {
            fingerprints.Add(SchemaFingerprint.FromParserView(view, _schemaEmitter.EmitParserView(view)));
        }

        foreach (var view in canonicalViews)
        {
            fingerprints.Add(SchemaFingerprint.FromCanonicalView(view, _schemaEmitter.EmitCanonicalView(view)));
        }

        foreach (var view in internalViews ?? [])
        {
            fingerprints.Add(SchemaFingerprint.FromInternalView(view, _schemaEmitter.EmitInternalView(view)));
        }

        return fingerprints
            .OrderBy(static fingerprint => fingerprint.ObjectName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}

public sealed record SchemaProvenanceRow(
    string ObjectName,
    string ObjectKind,
    string SchemaHash,
    string? CatalogVersion);