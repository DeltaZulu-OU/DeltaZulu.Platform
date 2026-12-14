using DeltaZulu.Platform.Domain.Analytics.Schema;
using DeltaZulu.Platform.Domain.Analytics.Schema.Definitions.Medallion.Bronze;
using DeltaZulu.Platform.Ingestion.PubSub;

namespace DeltaZulu.Platform.Data.DuckDb.Ingestion;

internal static class DuckDbBronzeRows
{
    internal static RawTableDef Table(string qualifiedName)
    {
        var name = SchemaObjectName.FromSimpleName(qualifiedName);
        if (!string.Equals(name.Schema, "bronze", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Bronze ingestion requires a bronze schema target.");
        return new RawTableDef(name.Schema, name.Name, BronzeSourceTables.SourceRecordColumns, "Bronze source envelope");
    }

    internal static IReadOnlyDictionary<string, object?> Values(RawLogEnvelope item)
    {
        item = item.Normalize();
        // Preserve the established UTC carrier and original evidence; DB02
        // qualification of native timestamp precision remains separate.
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ingest_time"] = item.IngestTimeUtc.UtcDateTime,
            ["source_name"] = item.SourceName,
            ["provider"] = item.Provider,
            ["host"] = item.Host,
            ["raw_log"] = item.RawLog,
            ["raw_text"] = item.RawText
        };
    }
}
