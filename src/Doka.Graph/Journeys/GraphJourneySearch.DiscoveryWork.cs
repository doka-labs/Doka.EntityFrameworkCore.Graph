namespace Doka.Graph;

internal sealed partial class GraphJourneySearch<TGraphKey, TNodeKey, TEdgeKey>
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    private sealed class DiscoveryWork : GraphJourneyWork<TNodeKey, TEdgeKey>
    {
        private readonly GraphJourneyDiagnostics? _diagnostics;
        private readonly GraphTraversalDirection _direction;
        private readonly IGraphJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;
        private GraphJourneyEdgeBatch<TNodeKey, TEdgeKey>? _batch;
        private IGraphJourneyEdgeCursor<TNodeKey, TEdgeKey>? _cursor;
        private int _position;
        private bool _reserved;

        internal DiscoveryWork(
            IGraphJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
            GraphTraversalDirection direction,
            GraphExecutionScope execution,
            GraphJourneyStateStore<TNodeKey, TEdgeKey> state,
            int parent,
            GraphJourneyPriority priority,
            GraphJourneyDiagnostics? diagnostics
        ) : base(execution, state, parent, priority, GraphRetainedRole.DiscoveryWork)
        {
            _source = source;
            _direction = direction;
            _diagnostics = diagnostics;
        }

        internal ref readonly GraphJourneyEdgeFacts<TNodeKey, TEdgeKey> Current => ref _batch![_position - 1];

        internal async ValueTask<bool> MoveNextAsync(
            CancellationToken cancellationToken
        )
        {
            if (_cursor is null)
            {
                Execution.Retain(1, GraphRetainedRole.SourceCursor);
                _reserved = true;
                Execution.Observations?.RecordWork(GraphObservationMetric.EdgeSourceOpens);
                _cursor = await _source
                    .OpenJourneyEdgesAsync(
                        State.Borrow(Parent)
                            .Node.Inspection.CanonicalKey,
                        _direction,
                        Execution,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            while (true)
            {
                Execution.Checkpoint(cancellationToken);

                if (_batch is not null
                    && _position < _batch.Count)
                {
                    _position++;

                    return true;
                }

                var previous = _batch;
                _batch = null;
                var cleanup = GraphReadCleanup.Capture(previous, null);
                NoteCleanupFailure(cleanup is not null);
                GraphReadCleanup.Throw(cleanup);
                _position = 0;
                Execution.Observations?.RecordWork(GraphObservationMetric.EdgeSourceReads);
                _batch = await _cursor
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false);

                Execution.Observations?.RecordWork(
                    _batch is null
                        ? GraphObservationMetric.EdgeSourceEofs
                        : GraphObservationMetric.EdgeRowsReturned,
                    _batch?.Count ?? 1);

                if (_diagnostics is not null)
                {
                    _diagnostics.SourceReads++;
                }

                if (_batch is null)
                {
                    return false;
                }
            }
        }

        protected override async ValueTask<Exception?> CloseAsync(
            Exception? primary
        )
        {
            primary = GraphReadCleanup.Capture(_batch, primary);
            _batch = null;
            if (_cursor is not null)
            {
                Execution.Observations?.RecordWork(GraphObservationMetric.CursorCleanups);
            }

            primary = await GraphReadCleanup
                .CaptureAsync(_cursor, primary)
                .ConfigureAwait(false);

            _cursor = null;

            if (_reserved)
            {
                _reserved = false;
                primary = GraphReadCleanup.Release(Execution, 1, primary, GraphRetainedRole.SourceCursor);
            }

            return primary;
        }
    }
}
