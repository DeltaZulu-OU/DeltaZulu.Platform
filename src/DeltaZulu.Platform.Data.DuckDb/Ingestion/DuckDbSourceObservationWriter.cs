using DeltaZulu.Platform.Domain.Analytics.Observability;
using DeltaZulu.Platform.Domain.Analytics.Schema;
using DeltaZulu.Platform.Domain.Analytics.Schema.Definitions.Internal;

namespace DeltaZulu.Platform.Data.DuckDb.Ingestion;

public sealed class DuckDbSourceObservationWriter(SchemaApplier applier)
    : DuckDbAppendOnlyWriterBase<SourceObservationSnapshot>(applier)
{
    protected override InternalTableDef Table => InternalSchemaCatalog.SourceObservations;

    protected override IReadOnlyDictionary<string, object?> RowValues(SourceObservationSnapshot s) =>
        new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ObservedAt"] = s.ObservedAtUtc,
            ["WindowStart"] = s.WindowStartUtc,
            ["WindowEnd"] = s.WindowEndUtc,
            ["TenantId"] = s.TenantId,
            ["AgentId"] = s.AgentId,
            ["HostId"] = s.HostId,
            ["SourceInstanceId"] = NullIfEmpty(s.SourceInstanceId),
            ["SourceType"] = s.SourceType,
            ["ResourceFamily"] = NullIfEmpty(s.ResourceFamily),
            ["Provider"] = NullIfEmpty(s.Provider),
            ["Channel"] = s.Channel,
            ["ProfileId"] = NullIfEmpty(s.ProfileId),
            ["ProfileVersionId"] = NullIfEmpty(s.ProfileVersionId),
            ["IsEnabled"] = s.IsEnabled,
            ["CanRead"] = s.CanRead,
            ["LastReadAt"] = s.LastReadAtUtc,
            ["ReadErrorCount"] = s.ReadErrorCount,
            ["LastError"] = NullIfEmpty(s.LastError),
            ["ReadCount"] = s.ReadCount,
            ["KeptAfterFilterCount"] = s.KeptAfterFilterCount,
            ["DiscardedCount"] = s.DiscardedCount,
            ["ForwardedCount"] = s.ForwardedCount,
            ["ForwardFailedCount"] = s.ForwardFailedCount
        };
}
