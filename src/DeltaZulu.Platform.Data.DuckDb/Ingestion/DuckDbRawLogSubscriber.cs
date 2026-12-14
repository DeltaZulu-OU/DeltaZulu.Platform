using DeltaZulu.Platform.Ingestion.PubSub;

namespace DeltaZulu.Platform.Data.DuckDb.Ingestion;

/// <summary>
/// Consumes raw-log pub-sub batches into DuckDB Bronze tables. The channel-to-table
/// map is supplied by composition so Proton, lake, and other consumers can use
/// the same published raw-log stream without depending on DuckDB.
/// </summary>
public sealed class DuckDbRawLogSubscriber : IRawLogSubscriber, IDisposable
{
    private const int DefaultMaxRowsPerInsert = 1_000;
    private readonly SchemaApplier _applier;
    private readonly int _maxRowsPerInsert;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly IReadOnlyDictionary<string, string> _tableByChannel;

    public DuckDbRawLogSubscriber(
        SchemaApplier applier,
        IReadOnlyDictionary<string, string> tableByChannel,
        int maxRowsPerInsert = DefaultMaxRowsPerInsert)
    {
        ArgumentNullException.ThrowIfNull(applier);
        ArgumentNullException.ThrowIfNull(tableByChannel);
        if (maxRowsPerInsert <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxRowsPerInsert), maxRowsPerInsert, "Insert chunks must contain at least one row.");
        }

        _applier = applier;
        _maxRowsPerInsert = maxRowsPerInsert;
        _tableByChannel = new Dictionary<string, string>(tableByChannel, StringComparer.OrdinalIgnoreCase);
    }

    public async ValueTask HandleAsync(RawLogBatch batch, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(batch);
        cancellationToken.ThrowIfCancellationRequested();

        if (batch.Count == 0)
        {
            return;
        }

        if (!_tableByChannel.TryGetValue(batch.Channel, out var tableName))
        {
            throw new InvalidOperationException($"No DuckDB Bronze table route is registered for raw-log channel '{batch.Channel}'.");
        }

        var table = DuckDbBronzeRows.Table(tableName);

        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            var rows = batch.Events.Select(DuckDbBronzeRows.Values).ToArray();
            _applier.AppendRows(table, rows, _maxRowsPerInsert, cancellationToken);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public void Dispose() => _writeGate.Dispose();

}
