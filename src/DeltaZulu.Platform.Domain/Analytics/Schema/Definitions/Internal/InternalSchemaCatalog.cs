namespace DeltaZulu.Platform.Domain.Analytics.Schema.Definitions.Internal;

/// <summary>
/// Internal metadata schema objects used by the hunting database runtime.
/// These tables are not exposed to KQL users and are not part of the Golden surface.
/// </summary>
public static class InternalSchemaCatalog
{
    public const string InternalSchema = "internal";
    public const string SchemaProvenanceTableName = "SchemaProvenance";
    public const string SeedBatchesTableName = "SeedBatches";


    public static readonly InternalTableDef SchemaProvenance = new(
        InternalSchema,
        SchemaProvenanceTableName,
        [
            new("ObjectName", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Fully qualified schema object name, for example golden.ProcessEvent."),
            new("ObjectKind", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Schema object kind, such as table, parser_view, or canonical_view."),
            new("SchemaHash", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Stable fingerprint of the emitted schema object definition."),
            new("CatalogVersion", DuckDbType.Varchar, KustoType.String, Nullable: true,
                Description: "Optional catalog or application schema version that produced the object."),
            new("AppliedAt", DuckDbType.Timestamp, KustoType.DateTime, Nullable: false,
                Description: "Timestamp when this provenance row was written.")
        ],
        Description: "Internal ledger of applied schema object fingerprints.");

    public static readonly InternalTableDef SeedBatches = new(
        InternalSchema,
        SeedBatchesTableName,
        [
            new("BatchId", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Stable identifier for the seed fixture batch."),
            new("TableName", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Fully qualified target table for the seed batch."),
            new("SourceName", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Source family or source system represented by the batch."),
            new("Scenario", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Scenario label, for example process.persistence or dns.nxdomain."),
            new("RowCount", DuckDbType.BigInt, KustoType.Long, Nullable: false,
                Description: "Expected number of rows inserted by the seed batch."),
            new("ContentHash", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Stable SHA-256 hash of the seed batch SQL/content."),
            new("CatalogVersion", DuckDbType.Varchar, KustoType.String, Nullable: true,
                Description: "Optional seed/catalog version that produced the batch."),
            new("AppliedAt", DuckDbType.Timestamp, KustoType.DateTime, Nullable: false,
                Description: "Timestamp when this seed batch was recorded.")
        ],
        Description: "Internal ledger of applied governed seed fixture batches.");

    public static readonly InternalTableDef BronzeStreamReceipts = new(
        InternalSchema, "bronze_stream_receipts",
        [
            new("topic", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("partition_id", DuckDbType.Integer, KustoType.Int, Nullable: false),
            new("stream_offset", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("event_id", DuckDbType.Varchar, KustoType.String, Nullable: false)
        ],
        Description: "Durable replay receipts for committed Bronze occurrences.",
        PrimaryKeyColumns: ["topic", "partition_id", "stream_offset", "event_id"]);

    public static readonly InternalTableDef SourceObservations = new(
        InternalSchema,
        "SourceObservations",
        [
            new("ObservedAt", DuckDbType.Timestamp, KustoType.DateTime, Nullable: false,
                Description: "Timestamp when this source observation was recorded by the agent."),
            new("WindowStart", DuckDbType.Timestamp, KustoType.DateTime, Nullable: true,
                Description: "Start of the observation measurement window."),
            new("WindowEnd", DuckDbType.Timestamp, KustoType.DateTime, Nullable: true,
                Description: "End of the observation measurement window."),
            new("TenantId", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Tenant identity. Required on every lake metric fact for safe joins."),
            new("AgentId", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Reporting agent identity."),
            new("HostId", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Host or device where the agent runs."),
            new("SourceInstanceId", DuckDbType.Varchar, KustoType.String, Nullable: true,
                Description: "Stable configured source instance identity when available."),
            new("SourceType", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Log source type such as WindowsEventLog, ETW, Sysmon, or DNSServer."),
            new("ResourceFamily", DuckDbType.Varchar, KustoType.String, Nullable: true,
                Description: "Normalized resource family such as EventLog, ETW, File, Process, or DNS."),
            new("Provider", DuckDbType.Varchar, KustoType.String, Nullable: true,
                Description: "Provider or publisher name when applicable."),
            new("Channel", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Source channel such as Security or Sysmon/Operational."),
            new("ProfileId", DuckDbType.Varchar, KustoType.String, Nullable: true,
                Description: "Control-plane profile identity projected into the lake."),
            new("ProfileVersionId", DuckDbType.Varchar, KustoType.String, Nullable: true,
                Description: "Control-plane profile version projected into the lake."),
            new("IsEnabled", DuckDbType.Boolean, KustoType.Bool, Nullable: false,
                Description: "Whether the source was enabled at observation time."),
            new("CanRead", DuckDbType.Boolean, KustoType.Bool, Nullable: false,
                Description: "Whether the source was readable at observation time."),
            new("LastReadAt", DuckDbType.Timestamp, KustoType.DateTime, Nullable: true,
                Description: "Last successful source read reported by the agent."),
            new("ReadErrorCount", DuckDbType.BigInt, KustoType.Long, Nullable: false,
                Description: "Read errors observed in the window."),
            new("LastError", DuckDbType.Varchar, KustoType.String, Nullable: true,
                Description: "Latest source read or forwarding error reported by the agent."),
            new("ReadCount", DuckDbType.BigInt, KustoType.Long, Nullable: false,
                Description: "Events read from the source in the window."),
            new("KeptAfterFilterCount", DuckDbType.BigInt, KustoType.Long, Nullable: false,
                Description: "Events retained after filter evaluation."),
            new("DiscardedCount", DuckDbType.BigInt, KustoType.Long, Nullable: false,
                Description: "Events discarded by filter rules."),
            new("ForwardedCount", DuckDbType.BigInt, KustoType.Long, Nullable: false,
                Description: "Events successfully forwarded to the platform."),
            new("ForwardFailedCount", DuckDbType.BigInt, KustoType.Long, Nullable: false,
                Description: "Events that failed to forward.")
        ],
        Description: "Append-only time-series ledger of agent source observation snapshots.");

    public static readonly InternalTableDef AgentObservations = new(
        InternalSchema,
        "AgentObservations",
        [
            new("ObservedAt", DuckDbType.Timestamp, KustoType.DateTime, Nullable: false,
                Description: "Timestamp when this agent observation was recorded."),
            new("TenantId", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Tenant identity. Required on every lake metric fact for safe joins."),
            new("AgentId", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Agent identity."),
            new("HostId", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Stable host identity reported by the agent."),
            new("Hostname", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Human-readable host name reported by the agent."),
            new("Platform", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Agent platform such as Windows, Linux, macOS, or appliance."),
            new("AgentVersion", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Runtime agent version."),
            new("LastSeenAt", DuckDbType.Timestamp, KustoType.DateTime, Nullable: true,
                Description: "Last heartbeat or control-plane check-in time."),
            new("IsEnabled", DuckDbType.Boolean, KustoType.Bool, Nullable: false,
                Description: "Whether the agent is enabled in control-plane state."),
            new("ReportedStatus", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Raw status reported by the agent."),
            new("BufferPressure", DuckDbType.Double, KustoType.Real, Nullable: false,
                Description: "Agent buffer pressure as a 0..1 value."),
            new("QueueDepth", DuckDbType.BigInt, KustoType.Long, Nullable: false,
                Description: "Queued events or chunks waiting to flush."),
            new("DroppedCount", DuckDbType.BigInt, KustoType.Long, Nullable: false,
                Description: "Events or chunks dropped by local policy."),
            new("ForwardFailedCount", DuckDbType.BigInt, KustoType.Long, Nullable: false,
                Description: "Forwarding failures reported by the agent."),
            new("DesiredConfigVersionId", DuckDbType.Varchar, KustoType.String, Nullable: true,
                Description: "Desired daemon config version from the control plane."),
            new("AppliedConfigVersionId", DuckDbType.Varchar, KustoType.String, Nullable: true,
                Description: "Daemon config version currently applied by the agent."),
            new("DesiredProfileVersionId", DuckDbType.Varchar, KustoType.String, Nullable: true,
                Description: "Desired source profile version from the control plane."),
            new("AppliedProfileVersionId", DuckDbType.Varchar, KustoType.String, Nullable: true,
                Description: "Source profile version currently applied by the agent.")
        ],
        Description: "Append-only time-series ledger of agent runtime and projected control-plane state.");

    public static readonly InternalViewDef SourceLatest = new(
        InternalSchema,
        "SourceLatest",
        InternalViewKind.SourceLatest,
        [
            new("ObservedAt", DuckDbType.Timestamp, KustoType.DateTime, Nullable: false),
            new("TenantId", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("AgentId", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("HostId", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("SourceIdentity", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("SourceInstanceId", DuckDbType.Varchar, KustoType.String, Nullable: true),
            new("SourceType", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("ResourceFamily", DuckDbType.Varchar, KustoType.String, Nullable: true),
            new("Provider", DuckDbType.Varchar, KustoType.String, Nullable: true),
            new("Channel", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("ProfileId", DuckDbType.Varchar, KustoType.String, Nullable: true),
            new("ProfileVersionId", DuckDbType.Varchar, KustoType.String, Nullable: true),
            new("IsEnabled", DuckDbType.Boolean, KustoType.Bool, Nullable: false),
            new("CanRead", DuckDbType.Boolean, KustoType.Bool, Nullable: false),
            new("LastReadAt", DuckDbType.Timestamp, KustoType.DateTime, Nullable: true),
            new("ReadErrorCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("LastError", DuckDbType.Varchar, KustoType.String, Nullable: true),
            new("ReadCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("KeptAfterFilterCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("DiscardedCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("ForwardedCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("ForwardFailedCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("HealthStatus", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("DiscardRatio", DuckDbType.Double, KustoType.Real, Nullable: false)
        ],
        Description: "Latest observation per tenant/source/agent with computed health status.");

    public static readonly InternalViewDef AgentLatest = new(
        InternalSchema,
        "AgentLatest",
        InternalViewKind.AgentLatest,
        [
            new("ObservedAt", DuckDbType.Timestamp, KustoType.DateTime, Nullable: false),
            new("TenantId", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("AgentId", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("HostId", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("Hostname", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("Platform", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("AgentVersion", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("LastSeenAt", DuckDbType.Timestamp, KustoType.DateTime, Nullable: true),
            new("IsEnabled", DuckDbType.Boolean, KustoType.Bool, Nullable: false),
            new("ReportedStatus", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("BufferPressure", DuckDbType.Double, KustoType.Real, Nullable: false),
            new("QueueDepth", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("DroppedCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("ForwardFailedCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("DesiredConfigVersionId", DuckDbType.Varchar, KustoType.String, Nullable: true),
            new("AppliedConfigVersionId", DuckDbType.Varchar, KustoType.String, Nullable: true),
            new("DesiredProfileVersionId", DuckDbType.Varchar, KustoType.String, Nullable: true),
            new("AppliedProfileVersionId", DuckDbType.Varchar, KustoType.String, Nullable: true),
            new("ConfigDriftStatus", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("ConfigDrift", DuckDbType.Boolean, KustoType.Bool, Nullable: false),
            new("ConnectivityStatus", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("PipelineStatus", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("HealthStatus", DuckDbType.Varchar, KustoType.String, Nullable: false)
        ],
        Description: "Latest observation per tenant/agent with computed health status and drift.");

    public static readonly InternalViewDef SourceHealthSummary = new(
        InternalSchema,
        "SourceHealthSummary",
        InternalViewKind.SourceHealthSummary,
        [
            new("TenantId", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("SourceCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("AgentCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("HealthyCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("DegradedCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("DisabledCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("InactiveCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalForwarded", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalDiscarded", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalForwardFailed", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalRead", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalKept", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalReadErrors", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("OverallDiscardRatio", DuckDbType.Double, KustoType.Real, Nullable: false),
            new("ForwardingYield", DuckDbType.Double, KustoType.Real, Nullable: false),
            new("ForwardFailureRate", DuckDbType.Double, KustoType.Real, Nullable: false),
            new("ReadErrorRate", DuckDbType.Double, KustoType.Real, Nullable: false)
        ],
        Description: "Tenant-scoped aggregate health and utilization summary across latest source observations.");

    public static readonly InternalViewDef AgentHealthSummary = new(
        InternalSchema,
        "AgentHealthSummary",
        InternalViewKind.AgentHealthSummary,
        [
            new("TenantId", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("AgentCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("OnlineCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("StaleCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("OfflineCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("DegradedCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("DisabledCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("ConfigDriftCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalQueueDepth", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalDropped", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalForwardFailed", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("MaxBufferPressure", DuckDbType.Double, KustoType.Real, Nullable: false)
        ],
        Description: "Tenant-scoped aggregate health summary across latest agent observations.");

    public static readonly InternalViewDef ObservedCollectionCoverage = new(
        InternalSchema,
        "ObservedCollectionCoverage",
        InternalViewKind.ObservedCollectionCoverage,
        [
            new("TenantId", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("AgentId", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("Hostname", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("Platform", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("AgentHealthStatus", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("SourceCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("HealthySourceCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("DegradedSourceCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("InactiveSourceCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("DisabledSourceCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalForwarded", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("LatestAgentDroppedCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("SourceForwardFailedCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("AgentForwardFailedCount", DuckDbType.BigInt, KustoType.Long, Nullable: false)
        ],
        Description: "Observed-only agent-to-source coverage surface.");

    public static readonly InternalViewDef OverviewSummary = new(
        InternalSchema,
        "OverviewSummary",
        InternalViewKind.OverviewSummary,
        [
            new("TenantId", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("AgentCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("OnlineAgentCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("DegradedAgentCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("StaleAgentCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("OfflineAgentCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("ConfigDriftCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("SourceCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("HealthySourceCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("DegradedSourceCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("InactiveSourceCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("DisabledSourceCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalRead", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalKept", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalDiscarded", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalForwarded", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("SourceForwardFailedCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("AgentForwardFailedCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("OverallDiscardRatio", DuckDbType.Double, KustoType.Real, Nullable: false),
            new("MaxBufferPressure", DuckDbType.Double, KustoType.Real, Nullable: false)
        ],
        Description: "Tenant-scoped high-level Overview dashboard metric surface.");

    public static readonly InternalViewDef SourceUtilization = new(
        InternalSchema,
        "SourceUtilization",
        InternalViewKind.SourceUtilization,
        [
            .. SourceLatest.Columns,
            new("ForwardingYield", DuckDbType.Double, KustoType.Real, Nullable: false,
                Description: "Fraction of read events that were successfully forwarded (ForwardedCount / ReadCount)."),
            new("ForwardFailureRate", DuckDbType.Double, KustoType.Real, Nullable: false,
                Description: "Fraction of forward attempts that failed (ForwardFailedCount / (ForwardedCount + ForwardFailedCount))."),
            new("ReadErrorRate", DuckDbType.Double, KustoType.Real, Nullable: false,
                Description: "Read errors per event read (ReadErrorCount / ReadCount).")
        ],
        Description: "Per-source utilization: SourceLatest plus forwarding yield, forward failure rate, and read error rate.");

    public static readonly InternalViewDef SourceUtilizationByProfile = new(
        InternalSchema,
        "SourceUtilizationByProfile",
        InternalViewKind.SourceUtilizationByProfile,
        [
            new("TenantId", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("ProfileId", DuckDbType.Varchar, KustoType.String, Nullable: false,
                Description: "Resource profile identifier, or '(unassigned)' for sources with no profile linkage."),
            new("SourceCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("AgentCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalRead", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalKept", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalDiscarded", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalForwarded", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalForwardFailed", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalReadErrors", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("ForwardingYield", DuckDbType.Double, KustoType.Real, Nullable: false),
            new("DiscardRatio", DuckDbType.Double, KustoType.Real, Nullable: false),
            new("ForwardFailureRate", DuckDbType.Double, KustoType.Real, Nullable: false),
            new("ReadErrorRate", DuckDbType.Double, KustoType.Real, Nullable: false)
        ],
        Description: "Utilization rolled up by resource profile across every agent that uses it — the collection-quality view scoped to what an operator can actually edit.");

    public static readonly InternalViewDef AgentUtilization = new(
        InternalSchema,
        "AgentUtilization",
        InternalViewKind.AgentUtilization,
        [
            new("TenantId", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("AgentId", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("Hostname", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("AgentHealthStatus", DuckDbType.Varchar, KustoType.String, Nullable: false),
            new("DroppedCount", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("BufferPressure", DuckDbType.Double, KustoType.Real, Nullable: false),
            new("TotalRead", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalForwarded", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalDiscarded", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("TotalForwardFailed", DuckDbType.BigInt, KustoType.Long, Nullable: false),
            new("BufferDropRatio", DuckDbType.Double, KustoType.Real, Nullable: false,
                Description: "Fraction of buffer-eligible volume lost to buffer-overflow drops rather than forwarded (DroppedCount / (DroppedCount + TotalForwarded)). Distinguishes true data loss from intentional filter discard.")
        ],
        Description: "Agent-level utilization: read/forward/discard totals across its sources plus the buffer drop ratio.");

    public static IReadOnlyList<InternalTableDef> InternalTables =>
    [
        SchemaProvenance,
        SeedBatches,
        SourceObservations,
        AgentObservations,
        BronzeStreamReceipts
    ];

    public static IReadOnlyList<InternalViewDef> InternalViews =>
    [
        SourceLatest,
        AgentLatest,
        SourceHealthSummary,
        AgentHealthSummary,
        ObservedCollectionCoverage,
        OverviewSummary,
        SourceUtilization,
        SourceUtilizationByProfile,
        AgentUtilization
    ];
}
