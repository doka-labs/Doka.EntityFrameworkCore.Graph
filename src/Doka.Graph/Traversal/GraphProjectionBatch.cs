namespace Doka.Graph;

/// <summary>Owns committed projection rows and one synchronous append reservation for concrete read batches.</summary>
internal abstract class GraphProjectionBatch<TProjection> : IDisposable
{
    private int _count;
    private TProjection[]? _items;
    private bool _pending;

    /// <summary>Reserves administration before allocating bounded empty backing capacity.</summary>
    private protected GraphProjectionBatch(
        GraphExecutionScope execution,
        int capacity
    )
    {
        ArgumentNullException.ThrowIfNull(execution);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        execution.Retain(1, GraphRetainedRole.ProjectionBatch);

        try
        {
            _items = new TProjection[capacity];
            Execution = execution;
            execution.Observations?.ChangeCapacity(GraphObservationStorage.ProjectionSlots, 0, capacity);
        }
        catch (Exception primary)
        {
            execution.Observations?.RecordWork(GraphObservationMetric.Compensations);
            GraphReadCleanup.Throw(
                GraphReadCleanup.Release(
                    execution,
                    1,
                    primary,
                    GraphRetainedRole.ProjectionBatch));

            throw;
        }
    }

    /// <summary>Shares the existing scope with derived optional numeric probes, without another field.</summary>
    private protected GraphExecutionScope Execution { get; }

    /// <summary>Gets the number of committed live rows.</summary>
    internal int Count
    {
        get
        {
            EnsureLive();

            return _count;
        }
    }

    /// <summary>Borrows a committed row until its batch is disposed.</summary>
    internal ref readonly TProjection this[
        int index
    ]
    {
        get
        {
            EnsureLive();

            if ((uint)index >= (uint)_count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            return ref _items![index];
        }
    }

    /// <summary>Clears payload references and releases committed, pending and administration ownership once.</summary>
    public void Dispose()
    {
        if (_items is null)
        {
            return;
        }

        var capacity = _items.Length;
        Array.Clear(_items);
        _items = null;
        var rows = (long)_count
            + (_pending
                ? 1
                : 0);

        Execution.Observations?.RecordWork(GraphObservationMetric.ProjectionRowsCleared, _count);
        Execution.Observations?.RecordWork(GraphObservationMetric.ProjectionSlotsCleared, capacity);
        Execution.Observations?.RecordWork(GraphObservationMetric.BatchCleanups);
        Execution.Observations?.ChangeCapacity(GraphObservationStorage.ProjectionSlots, capacity, 0);
        _count = 0;
        _pending = false;
        ReadOnlySpan<GraphRetainedRelease> releases = stackalloc GraphRetainedRelease[]
        {
            new(rows, GraphRetainedRole.ProjectionRow), new(1, GraphRetainedRole.ProjectionBatch),
        };

        Execution.ReleaseMany(releases);
    }

    /// <summary>Acquires capacity before a derived append constructs its complete typed projection.</summary>
    private protected void ReserveRow()
    {
        EnsureLive();

        if (_pending || _count == _items!.Length)
        {
            throw new InvalidOperationException("The batch cannot accept another projection reservation.");
        }

        Execution.Retain(1, GraphRetainedRole.ProjectionRow);
        _pending = true;
    }

    /// <summary>Commits a synchronously constructed row into its already reserved slot.</summary>
    private protected void CommitRow(
        TProjection projection
    )
    {
        EnsureLive();

        if (!_pending)
        {
            throw new InvalidOperationException("The projection has no reserved slot.");
        }

        _items![_count++] = projection;
        _pending = false;
        Execution.Observations?.RecordWork(GraphObservationMetric.ProjectionRowsCommitted);
        Execution.Observations?.RecordWork(GraphObservationMetric.ProjectionRowsCopied);
    }

    /// <summary>Compensates failed construction without masking the original error.</summary>
    private protected void CancelRow(
        Exception primary
    )
    {
        if (_pending)
        {
            _pending = false;
            Execution.Observations?.RecordWork(GraphObservationMetric.Compensations);
            GraphReadCleanup.Throw(
                GraphReadCleanup.Release(
                    Execution,
                    1,
                    primary,
                    GraphRetainedRole.ProjectionRow));
        }

        GraphReadCleanup.Throw(primary);
    }

    /// <summary>Rejects consumers after ownership has been released.</summary>
    private void EnsureLive() => ObjectDisposedException.ThrowIf(_items is null, this);
}
