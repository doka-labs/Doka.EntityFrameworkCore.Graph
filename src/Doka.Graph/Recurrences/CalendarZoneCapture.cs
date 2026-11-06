namespace Doka.Graph;

/// <summary>Owns one operation's captured zone and every live raw or prepared metadata record.</summary>
/// <remarks>Snapshot borrows must end before disposal; cache entries remain their caller's responsibility.</remarks>
internal sealed class CalendarZoneCapture : IDisposable
{
    private readonly GraphExecutionScope _execution;
    private bool _disposed;
    private long _records;
    private CalendarZoneSnapshot? _snapshot;

    /// <summary>Reserves the metadata owner before constructing its variable rule and offset storage.</summary>
    internal CalendarZoneCapture(
        GraphExecutionScope execution
    )
    {
        ArgumentNullException.ThrowIfNull(execution);
        _execution = execution;
        execution.Retain(1);
        _records = 1;
    }

    /// <summary>Borrows the immutable completed zone while this capture remains live.</summary>
    internal CalendarZoneSnapshot Snapshot
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return _snapshot ?? throw new InvalidOperationException("The calendar zone capture is not complete.");
        }
    }

    /// <summary>Releases the snapshot exactly once, including after cancellation or budget exhaustion.</summary>
    public void Dispose() => GraphReadCleanup.Throw(Release());

    /// <summary>Checks shared cancellation and elapsed time without charging graph transitions.</summary>
    internal void Checkpoint() => _execution.Checkpoint();

    /// <summary>Reserves concrete future metadata records before allocating or copying their storage.</summary>
    internal void Retain(
        long count
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var records = checked(_records + count);
        _execution.Retain(count);
        _records = records;
    }

    /// <summary>Retires scratch records immediately after their last owned container reference is cleared.</summary>
    internal void ReleaseRecords(
        long count
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, _records);
        _records -= count;
        _execution.Release(count);
    }

    /// <summary>Publishes the one completed snapshot after capture scratch has relinquished ownership.</summary>
    internal void Publish(
        CalendarZoneSnapshot snapshot
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(snapshot);

        if (_snapshot is not null)
        {
            throw new InvalidOperationException("The calendar zone capture is already complete.");
        }

        _execution.Checkpoint();
        _snapshot = snapshot;
    }

    /// <summary>Clears the snapshot and retains a primary failure alongside independent release failure.</summary>
    internal Exception? Release(
        Exception? primary = null
    )
    {
        if (_disposed)
        {
            return primary;
        }

        _disposed = true;
        _snapshot = null;
        var records = _records;
        _records = 0;

        return GraphReadCleanup.Release(_execution, records, primary);
    }
}
