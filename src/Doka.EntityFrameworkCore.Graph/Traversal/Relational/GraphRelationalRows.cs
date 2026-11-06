namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns a bounded detached EF page and the reservations acquired before materialization.</summary>
internal sealed class GraphRelationalRows<T> : IDisposable
{
    private readonly GraphExecutionScope _execution;
    private long _owned;
    private List<T>? _rows;

    private GraphRelationalRows(
        GraphExecutionScope execution,
        List<T> rows,
        int capacity
    )
    {
        _execution = execution;
        _rows = rows;
        _owned = rows.Count;
        Capacity = capacity;
    }

    internal IReadOnlyList<T> Rows => _rows ?? throw new ObjectDisposedException(nameof(GraphRelationalRows<T>));
    internal int Count => Rows.Count;
    internal int Capacity { get; }

    /// <summary>Gets current actual List backing slots, distinct from the requested read reservation.</summary>
    internal int BackingCapacity => _rows?.Capacity ?? 0;

    internal T this[
        int index
    ] => Rows[index];

    /// <inheritdoc />
    public void Dispose()
    {
        if (_rows is null)
        {
            return;
        }

        _rows.Clear();
        _rows = null;
        _execution.Release(_owned + 1);
        _owned = 0;
    }

    /// <summary>Reserves the full bounded page before EF can create row objects.</summary>
    internal static async ValueTask<GraphRelationalRows<T>?> ReadAsync(
        IQueryable<T> query,
        GraphExecutionScope execution,
        int maximum,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximum);
        execution.Checkpoint(cancellationToken);
        var capacity = maximum;

        if (execution.RemainingRetainedRecords is { } remaining)
        {
            capacity = (int)Math.Min(capacity, Math.Max(0, remaining - 1));
        }

        if (capacity == 0)
        {
            // WHY: A scalar existence witness distinguishes EOF from a real reservation failure.
            if (await query
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
            }

            return null;
        }

        execution.Retain((long)capacity + 1);
        var reserved = true;

        try
        {
            var rows = await query
                .Take(capacity)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            execution.Checkpoint(cancellationToken);
            var result = new GraphRelationalRows<T>(execution, rows, capacity);
            execution.Release(capacity - rows.Count);
            reserved = false;

            return result;
        }
        finally
        {
            if (reserved)
            {
                execution.Release((long)capacity + 1);
            }
        }
    }

    /// <summary>Transfers one already reserved row into an operation-local longer-lived owner.</summary>
    internal T DetachFirst()
    {
        if (_rows is not { Count: > 0 }
            || _owned != _rows.Count)
        {
            throw new InvalidOperationException("A bounded first row cannot be transferred twice.");
        }

        var result = _rows[0];
        _rows[0] = default!;
        _owned--;

        return result;
    }
}
