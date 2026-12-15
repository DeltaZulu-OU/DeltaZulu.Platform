using DeltaZulu.Platform.Domain.Analytics.Schema;

namespace DeltaZulu.Platform.Data.DuckDb.Sql;

/// <summary>Native analytical view implementations. Only declared view kinds are accepted.</summary>
internal static class InternalViewSql
{
    /// <summary>Zero-safe ratio: 0 when the denominator is not positive, else numerator/denominator as a double.</summary>
    private static string SafeRatio(string numerator, string denominator) =>
        $"CASE WHEN {denominator} > 0 THEN CAST({numerator} AS DOUBLE) / ({denominator}) ELSE 0 END";

    internal static string Body(InternalViewKind kind) => kind switch
    {
        InternalViewKind.SourceLatest => $"""
            SELECT
                ObservedAt,
                TenantId,
                AgentId,
                HostId,
                SourceIdentity,
                SourceInstanceId,
                SourceType,
                ResourceFamily,
                Provider,
                Channel,
                ProfileId,
                ProfileVersionId,
                IsEnabled,
                CanRead,
                LastReadAt,
                ReadErrorCount,
                LastError,
                ReadCount,
                KeptAfterFilterCount,
                DiscardedCount,
                ForwardedCount,
                ForwardFailedCount,
                CASE
                    WHEN NOT IsEnabled THEN 'Disabled'
                    WHEN NOT CanRead OR ReadErrorCount > 0 OR ForwardFailedCount > 0 THEN 'Degraded'
                    WHEN ReadCount = 0 THEN 'Inactive'
                    ELSE 'Healthy'
                END AS HealthStatus,
                {SafeRatio("DiscardedCount", "ReadCount")} AS DiscardRatio
            FROM (
                SELECT *,
                    COALESCE(NULLIF(SourceInstanceId, ''), SourceType || ':' || Channel) AS SourceIdentity,
                    ROW_NUMBER() OVER (
                        PARTITION BY TenantId, AgentId, COALESCE(NULLIF(SourceInstanceId, ''), SourceType || ':' || Channel)
                        ORDER BY ObservedAt DESC
                    ) AS _rn
                FROM internal.SourceObservations
            ) sub
            WHERE _rn = 1
            """,

        InternalViewKind.AgentLatest => """
            SELECT
                ObservedAt,
                TenantId,
                AgentId,
                HostId,
                Hostname,
                Platform,
                AgentVersion,
                LastSeenAt,
                IsEnabled,
                ReportedStatus,
                BufferPressure,
                QueueDepth,
                DroppedCount,
                ForwardFailedCount,
                DesiredConfigVersionId,
                AppliedConfigVersionId,
                DesiredProfileVersionId,
                AppliedProfileVersionId,
                CASE
                    WHEN DesiredConfigVersionId IS NULL AND AppliedConfigVersionId IS NULL
                         AND DesiredProfileVersionId IS NULL AND AppliedProfileVersionId IS NULL THEN 'Unknown'
                    WHEN DesiredConfigVersionId IS NULL OR DesiredProfileVersionId IS NULL THEN 'UnknownDesired'
                    WHEN AppliedConfigVersionId IS NULL OR AppliedProfileVersionId IS NULL THEN 'UnknownApplied'
                    WHEN DesiredConfigVersionId IS DISTINCT FROM AppliedConfigVersionId
                         OR DesiredProfileVersionId IS DISTINCT FROM AppliedProfileVersionId THEN 'Drifted'
                    ELSE 'InSync'
                END AS ConfigDriftStatus,
                (DesiredConfigVersionId IS NOT NULL AND AppliedConfigVersionId IS NOT NULL
                    AND DesiredProfileVersionId IS NOT NULL AND AppliedProfileVersionId IS NOT NULL
                    AND (DesiredConfigVersionId IS DISTINCT FROM AppliedConfigVersionId
                        OR DesiredProfileVersionId IS DISTINCT FROM AppliedProfileVersionId)) AS ConfigDrift,
                CASE
                    WHEN NOT IsEnabled THEN 'Disabled'
                    WHEN LastSeenAt IS NULL THEN 'Offline'
                    WHEN current_timestamp - LastSeenAt > INTERVAL '15 minutes' THEN 'Stale'
                    ELSE 'Online'
                END AS ConnectivityStatus,
                CASE
                    WHEN BufferPressure >= 0.85 OR DroppedCount > 0 OR ForwardFailedCount > 0 THEN 'Degraded'
                    ELSE 'Nominal'
                END AS PipelineStatus,
                CASE
                    WHEN NOT IsEnabled THEN 'Disabled'
                    WHEN LastSeenAt IS NULL THEN 'Offline'
                    WHEN current_timestamp - LastSeenAt > INTERVAL '15 minutes' THEN 'Stale'
                    WHEN BufferPressure >= 0.85 OR DroppedCount > 0 OR ForwardFailedCount > 0 THEN 'Degraded'
                    ELSE 'Online'
                END AS HealthStatus
            FROM (
                SELECT *,
                    ROW_NUMBER() OVER (
                        PARTITION BY TenantId, AgentId
                        ORDER BY ObservedAt DESC
                    ) AS _rn
                FROM internal.AgentObservations
            ) sub
            WHERE _rn = 1
            """,

        InternalViewKind.SourceHealthSummary => $"""
            SELECT
                TenantId,
                COUNT(*) AS SourceCount,
                COUNT(DISTINCT AgentId) AS AgentCount,
                COUNT(*) FILTER (WHERE HealthStatus = 'Healthy') AS HealthyCount,
                COUNT(*) FILTER (WHERE HealthStatus = 'Degraded') AS DegradedCount,
                COUNT(*) FILTER (WHERE HealthStatus = 'Disabled') AS DisabledCount,
                COUNT(*) FILTER (WHERE HealthStatus = 'Inactive') AS InactiveCount,
                CAST(COALESCE(SUM(ForwardedCount), 0) AS BIGINT) AS TotalForwarded,
                CAST(COALESCE(SUM(DiscardedCount), 0) AS BIGINT) AS TotalDiscarded,
                CAST(COALESCE(SUM(ForwardFailedCount), 0) AS BIGINT) AS TotalForwardFailed,
                CAST(COALESCE(SUM(ReadCount), 0) AS BIGINT) AS TotalRead,
                CAST(COALESCE(SUM(KeptAfterFilterCount), 0) AS BIGINT) AS TotalKept,
                CAST(COALESCE(SUM(ReadErrorCount), 0) AS BIGINT) AS TotalReadErrors,
                {SafeRatio("COALESCE(SUM(DiscardedCount), 0)", "COALESCE(SUM(ReadCount), 0)")} AS OverallDiscardRatio,
                {SafeRatio("COALESCE(SUM(ForwardedCount), 0)", "COALESCE(SUM(ReadCount), 0)")} AS ForwardingYield,
                {SafeRatio("COALESCE(SUM(ForwardFailedCount), 0)", "COALESCE(SUM(ForwardedCount), 0) + COALESCE(SUM(ForwardFailedCount), 0)")} AS ForwardFailureRate,
                {SafeRatio("COALESCE(SUM(ReadErrorCount), 0)", "COALESCE(SUM(ReadCount), 0)")} AS ReadErrorRate
            FROM internal.SourceLatest
            GROUP BY TenantId
            """,

        InternalViewKind.AgentHealthSummary => """
            SELECT
                TenantId,
                COUNT(*) AS AgentCount,
                COUNT(*) FILTER (WHERE HealthStatus = 'Online') AS OnlineCount,
                COUNT(*) FILTER (WHERE HealthStatus = 'Stale') AS StaleCount,
                COUNT(*) FILTER (WHERE HealthStatus = 'Offline') AS OfflineCount,
                COUNT(*) FILTER (WHERE HealthStatus = 'Degraded') AS DegradedCount,
                COUNT(*) FILTER (WHERE HealthStatus = 'Disabled') AS DisabledCount,
                COUNT(*) FILTER (WHERE ConfigDrift) AS ConfigDriftCount,
                CAST(COALESCE(SUM(QueueDepth), 0) AS BIGINT) AS TotalQueueDepth,
                CAST(COALESCE(SUM(DroppedCount), 0) AS BIGINT) AS TotalDropped,
                CAST(COALESCE(SUM(ForwardFailedCount), 0) AS BIGINT) AS TotalForwardFailed,
                COALESCE(MAX(BufferPressure), 0) AS MaxBufferPressure
            FROM internal.AgentLatest
            GROUP BY TenantId
            """,

        InternalViewKind.ObservedCollectionCoverage => """
            SELECT
                a.TenantId,
                a.AgentId,
                a.Hostname,
                a.Platform,
                a.HealthStatus AS AgentHealthStatus,
                COUNT(s.AgentId) AS SourceCount,
                COUNT(*) FILTER (WHERE s.HealthStatus = 'Healthy') AS HealthySourceCount,
                COUNT(*) FILTER (WHERE s.HealthStatus = 'Degraded') AS DegradedSourceCount,
                COUNT(*) FILTER (WHERE s.HealthStatus = 'Inactive') AS InactiveSourceCount,
                COUNT(*) FILTER (WHERE s.HealthStatus = 'Disabled') AS DisabledSourceCount,
                CAST(COALESCE(SUM(s.ForwardedCount), 0) AS BIGINT) AS TotalForwarded,
                COALESCE(MAX(a.DroppedCount), 0) AS LatestAgentDroppedCount,
                CAST(COALESCE(SUM(s.ForwardFailedCount), 0) AS BIGINT) AS SourceForwardFailedCount,
                COALESCE(MAX(a.ForwardFailedCount), 0) AS AgentForwardFailedCount
            FROM internal.AgentLatest a
            LEFT JOIN internal.SourceLatest s
                ON s.TenantId = a.TenantId
               AND s.AgentId = a.AgentId
            GROUP BY a.TenantId, a.AgentId, a.Hostname, a.Platform, a.HealthStatus
            """,

        InternalViewKind.OverviewSummary => """
            SELECT
                COALESCE(a.TenantId, s.TenantId) AS TenantId,
                COALESCE(a.AgentCount, 0) AS AgentCount,
                COALESCE(a.OnlineCount, 0) AS OnlineAgentCount,
                COALESCE(a.DegradedCount, 0) AS DegradedAgentCount,
                COALESCE(a.StaleCount, 0) AS StaleAgentCount,
                COALESCE(a.OfflineCount, 0) AS OfflineAgentCount,
                COALESCE(a.ConfigDriftCount, 0) AS ConfigDriftCount,
                COALESCE(s.SourceCount, 0) AS SourceCount,
                COALESCE(s.HealthyCount, 0) AS HealthySourceCount,
                COALESCE(s.DegradedCount, 0) AS DegradedSourceCount,
                COALESCE(s.InactiveCount, 0) AS InactiveSourceCount,
                COALESCE(s.DisabledCount, 0) AS DisabledSourceCount,
                COALESCE(s.TotalRead, 0) AS TotalRead,
                COALESCE(s.TotalKept, 0) AS TotalKept,
                COALESCE(s.TotalDiscarded, 0) AS TotalDiscarded,
                COALESCE(s.TotalForwarded, 0) AS TotalForwarded,
                COALESCE(s.TotalForwardFailed, 0) AS SourceForwardFailedCount,
                COALESCE(a.TotalForwardFailed, 0) AS AgentForwardFailedCount,
                COALESCE(s.OverallDiscardRatio, 0) AS OverallDiscardRatio,
                COALESCE(a.MaxBufferPressure, 0) AS MaxBufferPressure
            FROM internal.AgentHealthSummary a
            FULL OUTER JOIN internal.SourceHealthSummary s
                ON s.TenantId = a.TenantId
            """,

        InternalViewKind.SourceUtilization => $"""
            SELECT
                *,
                {SafeRatio("ForwardedCount", "ReadCount")} AS ForwardingYield,
                {SafeRatio("ForwardFailedCount", "CAST(ForwardedCount AS HUGEINT) + ForwardFailedCount")} AS ForwardFailureRate,
                {SafeRatio("ReadErrorCount", "ReadCount")} AS ReadErrorRate
            FROM internal.SourceLatest
            """,

        InternalViewKind.SourceUtilizationByProfile => $"""
            SELECT
                TenantId,
                COALESCE(NULLIF(ProfileId, ''), '(unassigned)') AS ProfileId,
                COUNT(*) AS SourceCount,
                COUNT(DISTINCT AgentId) AS AgentCount,
                CAST(COALESCE(SUM(ReadCount), 0) AS BIGINT) AS TotalRead,
                CAST(COALESCE(SUM(KeptAfterFilterCount), 0) AS BIGINT) AS TotalKept,
                CAST(COALESCE(SUM(DiscardedCount), 0) AS BIGINT) AS TotalDiscarded,
                CAST(COALESCE(SUM(ForwardedCount), 0) AS BIGINT) AS TotalForwarded,
                CAST(COALESCE(SUM(ForwardFailedCount), 0) AS BIGINT) AS TotalForwardFailed,
                CAST(COALESCE(SUM(ReadErrorCount), 0) AS BIGINT) AS TotalReadErrors,
                {SafeRatio("COALESCE(SUM(ForwardedCount), 0)", "COALESCE(SUM(ReadCount), 0)")} AS ForwardingYield,
                {SafeRatio("COALESCE(SUM(DiscardedCount), 0)", "COALESCE(SUM(ReadCount), 0)")} AS DiscardRatio,
                {SafeRatio("COALESCE(SUM(ForwardFailedCount), 0)", "COALESCE(SUM(ForwardedCount), 0) + COALESCE(SUM(ForwardFailedCount), 0)")} AS ForwardFailureRate,
                {SafeRatio("COALESCE(SUM(ReadErrorCount), 0)", "COALESCE(SUM(ReadCount), 0)")} AS ReadErrorRate
            FROM internal.SourceLatest
            GROUP BY TenantId, COALESCE(NULLIF(ProfileId, ''), '(unassigned)')
            """,

        InternalViewKind.AgentUtilization => $"""
            SELECT
                a.TenantId,
                a.AgentId,
                a.Hostname,
                a.HealthStatus AS AgentHealthStatus,
                a.DroppedCount,
                a.BufferPressure,
                CAST(COALESCE(SUM(s.ReadCount), 0) AS BIGINT) AS TotalRead,
                CAST(COALESCE(SUM(s.ForwardedCount), 0) AS BIGINT) AS TotalForwarded,
                CAST(COALESCE(SUM(s.DiscardedCount), 0) AS BIGINT) AS TotalDiscarded,
                CAST(COALESCE(SUM(s.ForwardFailedCount), 0) AS BIGINT) AS TotalForwardFailed,
                {SafeRatio("a.DroppedCount", "a.DroppedCount + COALESCE(SUM(s.ForwardedCount), 0)")} AS BufferDropRatio
            FROM internal.AgentLatest a
            LEFT JOIN internal.SourceLatest s
                ON s.TenantId = a.TenantId
               AND s.AgentId = a.AgentId
            GROUP BY a.TenantId, a.AgentId, a.Hostname, a.HealthStatus, a.DroppedCount, a.BufferPressure
            """,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };
}
