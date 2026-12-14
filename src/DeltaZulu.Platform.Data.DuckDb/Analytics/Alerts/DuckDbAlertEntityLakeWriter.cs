using System.Globalization;
using DeltaZulu.Platform.Domain.Analytics.AlertEntities;
using DeltaZulu.Platform.Domain.Analytics.Schema;

namespace DeltaZulu.Platform.Data.DuckDb.Analytics.Alerts;

/// <summary>Append-only writer using the existing typed Operations table contract.</summary>
public sealed class DuckDbAlertEntityLakeWriter(DuckDbConnectionFactory connectionFactory) : IAlertEntityLakeWriter
{
    private readonly SchemaApplier _applier = new(connectionFactory);
    private static InternalTableDef Table => OperationsSchemaContracts.AlertEntitiesTable;

    public Task EnsureInitializedAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _applier.EnsureTable(Table);
        return Task.CompletedTask;
    }

    public async Task AppendBatchAsync(IReadOnlyList<AlertEntityRecord> entities, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entities);
        if (entities.Count == 0) return;
        await EnsureInitializedAsync(cancellationToken);
        _applier.AppendRows(Table, entities.Select(RowValues).ToArray(), 1000, cancellationToken);
    }

    private static IReadOnlyDictionary<string, object?> RowValues(AlertEntityRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = row.Id,
            ["alert_id"] = row.AlertId,
            ["entity_type"] = row.EntityType,
            ["entity_value"] = row.EntityValue,
            ["role"] = row.Role,
            ["specificity_weight"] = row.SpecificityWeight,
            ["criticality_weight"] = row.CriticalityWeight,
            ["is_high_fanout"] = row.IsHighFanout,
            ["entity_value_json"] = row.EntityValueJson,
            ["entity_type_contract"] = row.EntityTypeContract,
            ["created_at_utc"] = TimestampText(row.CreatedAtUtc)
        };
    }

    // Preserve the previous UTC literal representation as a bound value.
    // TODO(DB02): qualify the exact physical timestamp range and precision.
    private static string TimestampText(DateTime value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}
