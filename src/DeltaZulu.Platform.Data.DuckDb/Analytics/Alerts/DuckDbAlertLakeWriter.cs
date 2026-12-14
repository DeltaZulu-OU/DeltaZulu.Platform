using System.Globalization;
using DeltaZulu.Platform.Domain.Analytics.Alerts;
using DeltaZulu.Platform.Domain.Analytics.Schema;

namespace DeltaZulu.Platform.Data.DuckDb.Analytics.Alerts;

/// <summary>Append-only writer using the existing typed Operations table contract.</summary>
public sealed class DuckDbAlertLakeWriter(DuckDbConnectionFactory connectionFactory) : IAlertLakeWriter
{
    private readonly SchemaApplier _applier = new(connectionFactory);
    private static InternalTableDef Table => OperationsSchemaContracts.AlertEventsTable;

    public Task EnsureInitializedAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _applier.EnsureTable(Table);
        return Task.CompletedTask;
    }

    public Task AppendAsync(AlertRecord alert, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(alert);
        return AppendBatchAsync([alert], cancellationToken);
    }

    public async Task AppendBatchAsync(IReadOnlyList<AlertRecord> alerts, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        if (alerts.Count == 0) return;
        await EnsureInitializedAsync(cancellationToken);
        _applier.AppendRows(Table, alerts.Select(RowValues).ToArray(), 1000, cancellationToken);
    }

    private static IReadOnlyDictionary<string, object?> RowValues(AlertRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = row.Id,
            ["detection_id"] = row.DetectionId,
            ["detection_version"] = row.DetectionVersion,
            ["detection_run_id"] = row.DetectionRunId,
            ["alert_time_utc"] = TimestampText(row.AlertTimeUtc),
            ["source_view"] = row.SourceView,
            ["source_event_id"] = row.SourceEventId,
            ["severity"] = row.Severity,
            ["confidence"] = row.Confidence,
            ["risk_score"] = row.RiskScore,
            ["evidence_json"] = row.EvidenceJson,
            ["evidence_hash"] = row.EvidenceHash,
            ["materialization_key"] = row.MaterializationKey,
            ["materialization_mode"] = row.MaterializationMode,
            ["rule_hash"] = row.RuleHash,
            ["is_suppressed"] = row.IsSuppressed,
            ["suppression_key"] = row.SuppressionKey,
            ["created_at_utc"] = TimestampText(row.CreatedAtUtc)
        };
    }

    // Preserve the previous UTC literal representation as a bound value.
    // TODO(DB02): qualify the exact physical timestamp range and precision.
    private static string TimestampText(DateTime value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}
