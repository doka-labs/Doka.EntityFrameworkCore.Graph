namespace Doka.Graph.Tests;

/// <summary>Exercises real asynchronous exception-source suspension, bounded payloads and fault identities.</summary>
internal sealed class ProbeRecurrenceExceptions : IGraphRecurrenceExceptionSource
{
    private readonly GraphWindowSetExceptionSource _inner;

    internal ProbeRecurrenceExceptions(
        GraphWindowSet windows,
        int batchSize = 1
    )
    {
        _inner = new GraphWindowSetExceptionSource(windows, batchSize);
    }

    internal TaskCompletionSource? OpenGate { get; init; }
    internal TaskCompletionSource? ReadGate { get; init; }
    internal TaskCompletionSource? DisposeGate { get; init; }
    internal Exception? ReadFailure { get; init; }
    internal int ReadFailureOnCall { get; init; } = 1;
    internal Action? BeforeReadFailure { get; init; }
    internal Exception? DisposeFailure { get; init; }
    internal int OpenCalls { get; private set; }
    internal int ReadCalls { get; private set; }
    internal int DisposeCalls { get; private set; }
    internal int LiveCursors { get; private set; }
    internal bool ReadStarted { get; private set; }
    internal bool ReadInProgress { get; private set; }
    internal bool DisposeStarted { get; private set; }

    public async ValueTask<IGraphRecurrenceExceptionCursor> OpenAsync(
        GraphTickRange coverage,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        OpenCalls++;

        if (OpenGate is { } gate)
        {
            await gate.Task.WaitAsync(cancellationToken);
        }

        var cursor = await _inner.OpenAsync(coverage, execution, cancellationToken);
        LiveCursors++;

        return new Cursor(this, cursor);
    }

    private sealed class Cursor : IGraphRecurrenceExceptionCursor
    {
        private readonly IGraphRecurrenceExceptionCursor _inner;
        private readonly ProbeRecurrenceExceptions _owner;
        private bool _disposed;

        internal Cursor(
            ProbeRecurrenceExceptions owner,
            IGraphRecurrenceExceptionCursor inner
        )
        {
            _owner = owner;
            _inner = inner;
        }

        public async ValueTask<GraphWindowBatch?> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            _owner.ReadCalls++;
            _owner.ReadStarted = true;
            _owner.ReadInProgress = true;

            try
            {
                if (_owner.ReadGate is { } gate)
                {
                    await gate.Task.WaitAsync(cancellationToken);
                }

                if (_owner.ReadFailure is { } failure
                    && _owner.ReadCalls == _owner.ReadFailureOnCall)
                {
                    _owner.BeforeReadFailure?.Invoke();

                    throw failure;
                }

                return await _inner.ReadAsync(cancellationToken);
            }
            finally
            {
                _owner.ReadInProgress = false;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _owner.DisposeStarted = true;

            if (_owner.DisposeGate is { } gate)
            {
                await gate.Task;
            }

            _owner.DisposeCalls++;
            _owner.LiveCursors--;
            var failure = await GraphReadCleanup.CaptureAsync(_inner, null);

            if (_owner.DisposeFailure is { } cleanup)
            {
                failure = GraphReadCleanup.Combine(failure, cleanup);
            }

            GraphReadCleanup.Throw(failure);
        }
    }
}
