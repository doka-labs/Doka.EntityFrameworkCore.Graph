namespace Doka.Graph.Tests;

public sealed partial class CalendarOwnershipTests
{
    private sealed class CancellationObservingExceptions : IGraphRecurrenceExceptionSource
    {
        private readonly GraphWindowSetExceptionSource _inner = new(GraphWindowSet.Empty, 1);

        public CancellationObservingExceptions(
            bool suspendRead
        )
        {
            SuspendRead = suspendRead;
        }

        private bool SuspendRead { get; }

        internal TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal CancellationToken OpenToken { get; private set; }
        internal CancellationToken ReadToken { get; private set; }

        public async ValueTask<IGraphRecurrenceExceptionCursor> OpenAsync(
            GraphTickRange coverage,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            OpenToken = cancellationToken;

            if (!SuspendRead)
            {
                await Gate.Task.WaitAsync(cancellationToken);
            }

            var inner = await _inner.OpenAsync(coverage, execution, cancellationToken);

            return new Cursor(this, inner);
        }

        private sealed class Cursor
            : IGraphRecurrenceExceptionCursor
        {
            private readonly IGraphRecurrenceExceptionCursor _inner;
            private readonly CancellationObservingExceptions _owner;

            public Cursor(
                CancellationObservingExceptions owner,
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
                _owner.ReadToken = cancellationToken;

                if (_owner.SuspendRead)
                {
                    await _owner.Gate.Task.WaitAsync(cancellationToken);
                }

                return await _inner.ReadAsync(cancellationToken);
            }

            public ValueTask DisposeAsync() => _inner.DisposeAsync();
        }
    }
}
