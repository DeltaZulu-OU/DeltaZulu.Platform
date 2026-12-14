using System.Security.Cryptography;
using System.Text.Json;

namespace DeltaZulu.Platform.Domain.Analytics.Schema;

/// <summary>
/// Deterministic fingerprints of declared schema objects, not a proof of
/// the live catalogue. The versioned payload preserves component boundaries,
/// physical declarations, column order and exact generated view SQL.
/// </summary>
public static class SchemaFingerprint
{
    public const string RawTableKind = "raw_table";
    public const string InternalTableKind = "internal_table";
    public const string ParserViewKind = "parser_view";
    public const string CanonicalViewKind = "canonical_view";
    public const string InternalViewKind = "internal_view";

    public static SchemaObjectFingerprint FromRawTable(RawTableDef table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return Compute(table, RawTableKind, new { table.SourceDescription });
    }

    public static SchemaObjectFingerprint FromInternalTable(InternalTableDef table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return Compute(table, InternalTableKind, new { primaryKey = table.PrimaryKeyColumns ?? [] });
    }

    public static SchemaObjectFingerprint FromParserView(ParserViewDef view, string emittedSql)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentException.ThrowIfNullOrWhiteSpace(emittedSql);
        return Compute(view, ParserViewKind, new
        {
            view.SourceName,
            view.CanonicalTarget,
            source = view.Mapping.Source,
            sql = emittedSql
        });
    }

    public static SchemaObjectFingerprint FromCanonicalView(CanonicalViewDef view, string emittedSql)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentException.ThrowIfNullOrWhiteSpace(emittedSql);
        return Compute(view, CanonicalViewKind, new { sources = view.ParserSources, sql = emittedSql });
    }

    public static SchemaObjectFingerprint FromInternalView(InternalViewDef view, string emittedSql)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentException.ThrowIfNullOrWhiteSpace(emittedSql);
        return Compute(view, InternalViewKind, new { sql = emittedSql });
    }

    private static SchemaObjectFingerprint Compute(SchemaObjectDef definition, string kind, object? details)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 2,
            definition.Schema,
            definition.Name,
            kind,
            columns = definition.Columns.Select(static column => new
            {
                column.Name,
                physical = column.EffectiveDuckDbType.ToSql(),
                logical = column.KustoType.ToKustoName(),
                column.Nullable
            }).ToArray(),
            details
        });
        // Do not collapse whitespace inside quoted identifiers, string literals,
        // regexes or comments. A textual difference may conservatively flag drift.
        var hash = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        return new SchemaObjectFingerprint(definition.QualifiedName, kind, hash);
    }
}

public sealed record SchemaObjectFingerprint(
    string ObjectName,
    string ObjectKind,
    string SchemaHash);
