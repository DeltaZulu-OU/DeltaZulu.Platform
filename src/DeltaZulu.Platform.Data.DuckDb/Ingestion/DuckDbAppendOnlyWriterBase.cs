using DeltaZulu.Platform.Domain.Analytics.Schema;

namespace DeltaZulu.Platform.Data.DuckDb.Ingestion;

/// <summary>Maps typed snapshots to declared fields and uses the shared atomic insert path.</summary>
public abstract class DuckDbAppendOnlyWriterBase<TSnapshot> : IDisposable
{
    private readonly SchemaApplier _applier;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    protected DuckDbAppendOnlyWriterBase(SchemaApplier applier)
    {
        ArgumentNullException.ThrowIfNull(applier);
        _applier = applier;
    }

    protected abstract InternalTableDef Table { get; }
    protected abstract IReadOnlyDictionary<string, object?> RowValues(TSnapshot snapshot);

    public Task AppendAsync(TSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return AppendBatchAsync([snapshot], cancellationToken);
    }

    public async Task AppendBatchAsync(IReadOnlyList<TSnapshot> snapshots, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        if (snapshots.Count == 0) return;
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            var rows = snapshots.Select(RowValues).ToArray();
            _applier.AppendRows(Table, rows, 1000, cancellationToken);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public void Dispose()
    {
        _writeGate.Dispose();
        GC.SuppressFinalize(this);
    }

    protected static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
