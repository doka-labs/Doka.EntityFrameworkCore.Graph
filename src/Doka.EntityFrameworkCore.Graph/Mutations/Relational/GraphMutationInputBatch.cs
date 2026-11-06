namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns bounded input-row capture before a native batch can normalize or apply it.</summary>
/// <remarks>Borrowed direct arrays keep their stage owner; newly read native arrays belong to this batch.</remarks>
internal sealed class GraphMutationInputBatch : IDisposable
{
    private readonly bool _borrowed;
    private readonly int _cells;
    private readonly GraphExecutionScope _execution;
    private readonly long _retained;
    private readonly GraphRelationalMutationInputRow[] _rows;
    private bool _captured;
    private bool _capturing;
    private bool _disposed;

    internal GraphMutationInputBatch(
        GraphExecutionScope execution,
        int capacity,
        int cells,
        bool borrowed
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(capacity, 16);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cells);
        _execution = execution;
        _cells = cells;
        _borrowed = borrowed;

        // WHY: Reserve before allocating or invoking the native reader. Each native row adds
        // its scalar array/cells; a direct-stage alias adds only its row wrapper, not another copy.
        _retained = checked(capacity
            * (borrowed
                ? 1L
                : cells + 2L)
            + 2L);

        execution.Retain(_retained);

        try
        {
            _rows = new GraphRelationalMutationInputRow[capacity];
        }
        catch
        {
            execution.Release(_retained);

            throw;
        }
    }

    /// <summary>Gets only the complete captured input after every native read has succeeded.</summary>
    internal IReadOnlyList<GraphRelationalMutationInputRow> Rows
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!_captured)
            {
                throw new InvalidOperationException("Complete the bounded input capture before applying its rows.");
            }

            return _rows;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (!_borrowed)
        {
            for (var index = 0; index < _rows.Length; index++)
            {
                if (_rows[index] is { } row)
                {
                    Array.Clear(row.Values);
                }
            }
        }

        Array.Clear(_rows);
        _execution.Release(_retained);
    }

    /// <summary>Captures each bounded row once without transferring it to a writing consumer early.</summary>
    internal async ValueTask CaptureAsync(
        Func<int, CancellationToken, ValueTask<GraphRelationalMutationInputRow>> read,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(read);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_capturing || _captured)
        {
            throw new InvalidOperationException("One native input batch can capture its rows only once.");
        }

        _capturing = true;

        for (var index = 0; index < _rows.Length; index++)
        {
            _execution.Checkpoint(cancellationToken);
            var row = await read(index, cancellationToken)
                .ConfigureAwait(false);

            _rows[index] = row;

            if (row.Values.Length != _cells
                || row.Ordinal < 0)
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "A captured input row changed its complete scalar layout or actual native ordinal.");
            }
        }

        _execution.Checkpoint(cancellationToken);
        _captured = true;
    }
}
