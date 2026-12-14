using DeltaZulu.Platform.Domain.Analytics.Observability;
using DeltaZulu.Platform.Domain.Analytics.Schema;
using DeltaZulu.Platform.Domain.Analytics.Schema.Definitions.Internal;

namespace DeltaZulu.Platform.Data.DuckDb.Ingestion;

public sealed class DuckDbAgentObservationWriter(SchemaApplier applier)
    : DuckDbAppendOnlyWriterBase<AgentObservationSnapshot>(applier)
{
    protected override InternalTableDef Table => InternalSchemaCatalog.AgentObservations;

    protected override IReadOnlyDictionary<string, object?> RowValues(AgentObservationSnapshot s) =>
        new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ObservedAt"] = s.ObservedAtUtc,
            ["TenantId"] = s.TenantId,
            ["AgentId"] = s.AgentId,
            ["HostId"] = s.HostId,
            ["Hostname"] = s.Hostname,
            ["Platform"] = s.Platform,
            ["AgentVersion"] = s.AgentVersion,
            ["LastSeenAt"] = s.LastSeenAtUtc,
            ["IsEnabled"] = s.IsEnabled,
            ["ReportedStatus"] = s.ReportedStatus,
            ["BufferPressure"] = s.BufferPressure,
            ["QueueDepth"] = s.QueueDepth,
            ["DroppedCount"] = s.DroppedCount,
            ["ForwardFailedCount"] = s.ForwardFailedCount,
            ["DesiredConfigVersionId"] = NullIfEmpty(s.DesiredConfigVersionId),
            ["AppliedConfigVersionId"] = NullIfEmpty(s.AppliedConfigVersionId),
            ["DesiredProfileVersionId"] = NullIfEmpty(s.DesiredProfileVersionId),
            ["AppliedProfileVersionId"] = NullIfEmpty(s.AppliedProfileVersionId)
        };
}
