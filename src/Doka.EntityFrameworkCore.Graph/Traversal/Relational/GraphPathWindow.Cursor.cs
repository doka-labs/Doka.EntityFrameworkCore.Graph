namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphPathWindow<TNodeKey, TEdgeKey, TCost>
{
    /// <summary>Transfers one complete, detached incident batch and retains no live reader.</summary>
    internal sealed class Cursor : IGraphEdgeCursor<TNodeKey, TEdgeKey>, IGraphCostEdgeCursor<TNodeKey, TEdgeKey, TCost>
    {
        private readonly GraphExecutionScope _execution;
        private readonly GraphPathWindow<TNodeKey, TEdgeKey, TCost> _owner;
        private GraphEdgeBatch<TNodeKey, TEdgeKey>? _structural;
        private GraphCostEdgeBatch<TNodeKey, TEdgeKey, TCost>? _weighted;

        internal Cursor(
            GraphPathWindow<TNodeKey, TEdgeKey, TCost> owner,
            GraphExecutionScope execution,
            (int Offset, int Count) range
        )
        {
            _owner = owner;
            _execution = execution;

            if (owner._cost is null)
            {
                _structural = new GraphEdgeBatch<TNodeKey, TEdgeKey>(execution, range.Count);
            }
            else
            {
                _weighted = new GraphCostEdgeBatch<TNodeKey, TEdgeKey, TCost>(execution, range.Count);
            }

            try
            {
                var reverse = owner._direction is GraphTraversalDirection.Reverse;
                var key = GraphRelationalSimpleEdgeIdentity<TNodeKey, TEdgeKey>.Constructor;

                for (var index = 0; index < range.Count; index++)
                {
                    execution.AcquireTransition();

                    // WHY: A descending seek reverses both index columns. Restore the ordinary
                    // ascending neighbor order within this one anchor before exposing its edges.
                    var position = owner._descending
                        ? range.Count - 1 - index
                        : index;

                    var row = owner._rows![range.Offset + position];

                    if (!row.Exists)
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.EndpointIntegrityViolation,
                            "A stored edge has no required scoped participating endpoint.");
                    }

                    var edge = reverse
                        ? key(row.Neighbor, row.Anchor, EdgeKind.Directed)
                        : key(row.Anchor, row.Neighbor, EdgeKind.Directed);

                    _structural?.Append(
                        row.Neighbor,
                        edge,
                        EdgeKind.Directed,
                        reverse,
                        examinationAlreadyCharged: true);

                    _weighted?.Append(
                        row.Neighbor,
                        edge,
                        EdgeKind.Directed,
                        row.Cost,
                        isReversed: reverse,
                        examinationAlreadyCharged: true);
                }
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(GraphReadCleanup.Capture(_structural ?? (IDisposable?)_weighted, primary));

                throw;
            }
        }

        ValueTask<GraphCostEdgeBatch<TNodeKey, TEdgeKey, TCost>?> IGraphCostEdgeCursor<TNodeKey, TEdgeKey, TCost>.
            ReadAsync(
                CancellationToken cancellationToken
            )
        {
            _owner._validate(_execution, cancellationToken);
            var batch = _weighted;
            _weighted = null;

            return ValueTask.FromResult(batch);
        }

        ValueTask<GraphEdgeBatch<TNodeKey, TEdgeKey>?> IGraphEdgeCursor<TNodeKey, TEdgeKey>.ReadAsync(
            CancellationToken cancellationToken
        )
        {
            _owner._validate(_execution, cancellationToken);
            var batch = _structural;
            _structural = null;

            return ValueTask.FromResult(batch);
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            _structural?.Dispose();
            _weighted?.Dispose();
            _structural = null;
            _weighted = null;

            return ValueTask.CompletedTask;
        }
    }
}
