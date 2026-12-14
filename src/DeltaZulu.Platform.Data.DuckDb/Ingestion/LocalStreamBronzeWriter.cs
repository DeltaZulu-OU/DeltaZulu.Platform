using Dapper;
using DeltaZulu.LocalStream;
using DeltaZulu.Platform.Ingestion.PubSub;
using DeltaZulu.Platform.Domain.Analytics.Schema.Definitions.Internal;

namespace DeltaZulu.Platform.Data.DuckDb.Ingestion;

/// <summary>Persists stream occurrences and their receipts in one lake transaction.
/// This is replay deduplication, not source-event deduplication.
/// Requires a dedicated connection and a single writer instance.</summary>
public sealed class LocalStreamBronzeWriter : IDisposable
{
    private readonly DuckDbConnectionFactory _factory;
    private readonly IReadOnlyDictionary<string, string> _routes;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _receiptsReady;

    public LocalStreamBronzeWriter(DuckDbConnectionFactory factory, IReadOnlyDictionary<string, string> routes)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _routes = new Dictionary<string, string>(routes, StringComparer.OrdinalIgnoreCase);
    }

    public async ValueTask WriteAsync(StreamRecord<RawLogEnvelope> entry, CancellationToken cancellationToken = default)
    {
        var item = entry.Payload.Normalize();
        if (!_routes.TryGetValue(item.Channel, out var route))
            throw new InvalidOperationException($"Invalid Bronze route for '{item.Channel}'.");
        var table = DuckDbBronzeRows.Table(route);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_receiptsReady)
            {
                new SchemaApplier(_factory).EnsureTable(InternalSchemaCatalog.BronzeStreamReceipts);
                _receiptsReady = true;
            }

            using var lease = _factory.AcquireConnection();
            var connection = lease.Connection;
            using var transaction = connection.BeginTransaction();
            var key = new { topic = entry.Topic, partition_id = entry.Partition, stream_offset = entry.Offset, event_id = entry.EventId };
            if (connection.ExecuteScalar<long>("SELECT count(*) FROM internal.bronze_stream_receipts WHERE topic=$topic AND partition_id=$partition_id AND stream_offset=$stream_offset AND event_id=$event_id", key, transaction) == 0)
            {
                DuckDbInsertRows.Execute(connection, transaction, table,
                    [DuckDbBronzeRows.Values(item)], 0, 1);
                DuckDbInsertRows.Execute(connection, transaction, InternalSchemaCatalog.BronzeStreamReceipts,
                    [new Dictionary<string, object?>
                    {
                        ["topic"] = entry.Topic,
                        ["partition_id"] = entry.Partition,
                        ["stream_offset"] = entry.Offset,
                        ["event_id"] = entry.EventId
                    }], 0, 1);
            }
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();
}
