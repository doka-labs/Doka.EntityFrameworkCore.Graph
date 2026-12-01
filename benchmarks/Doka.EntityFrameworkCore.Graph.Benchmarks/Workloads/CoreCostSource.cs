namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Provides immutable bounded indexed projections to the actual Core engines.</summary>
internal sealed class CoreCostSource<TCost> : IGraphCostReadSource<string, int, int, TCost>
    where TCost : struct, IComparable<TCost>
{
    private readonly CoreCostEdge<TCost>[] _edges;
    private readonly CoreCostEdge<TCost>[][] _incoming;
    private readonly CoreCostEdge<TCost>[][] _outgoing;

    internal CoreCostSource(
        int nodes,
        CoreCostEdge<TCost>[] edges
    )
    {
        _edges = edges;
        var outgoing = new List<CoreCostEdge<TCost>>[nodes];
        var incoming = new List<CoreCostEdge<TCost>>[nodes];

        for (var node = 0; node < nodes; node++)
        {
            outgoing[node] = [];
            incoming[node] = [];
        }

        foreach (var edge in edges)
        {
            outgoing[edge.Source]
                .Add(edge);

            incoming[edge.Target]
                .Add(edge);
        }

        _outgoing = outgoing
            .Select(rows => rows.ToArray())

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        _incoming = incoming
            .Select(rows => rows.ToArray())

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    public GraphReference<string> Graph { get; } = new("benchmark.core.weighted");
    public GraphRules Rules { get; } = new(GraphKind.Directed, allowSelfLoops: false, isMultigraph: true);
    public IEqualityComparer<int> NodeComparer => EqualityComparer<int>.Default;
    public IEqualityComparer<int> EdgeComparer => EqualityComparer<int>.Default;

    public ValueTask<GraphNodeInspection<int>> InspectNodeAsync(
        int key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);

        return ValueTask.FromResult(
            (uint)key < (uint)_outgoing.Length
                ? new GraphNodeInspection<int>(key)
                : default);
    }

    public ValueTask EnsureCostContractAsync(
        GraphCostQualification qualification,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        // WHY: Charge each transition and check cancellation before reading its indexed edge value.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _edges.Length; index++)
        {
            execution.Checkpoint(cancellationToken);
            execution.AcquireTransition();

            if (_edges[index]
                    .Cost
                    .CompareTo(default)
                < 0)
            {
                throw new GraphCostContractException(GraphCostFailureReason.NegativeValue);
            }
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask<IGraphEdgeCursor<int, int>> OpenEdgesAsync(
        int canonicalNode,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);

        return ValueTask.FromResult<IGraphEdgeCursor<int, int>>(
            new StructuralCursor(
                Rows(canonicalNode, direction),
                direction == GraphTraversalDirection.Reverse,
                execution));
    }

    public ValueTask<IGraphCostEdgeCursor<int, int, TCost>> OpenCostEdgesAsync(
        int canonicalNode,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);

        return ValueTask.FromResult<IGraphCostEdgeCursor<int, int, TCost>>(
            new CostCursor(
                Rows(canonicalNode, direction),
                direction == GraphTraversalDirection.Reverse,
                execution));
    }

    private CoreCostEdge<TCost>[] Rows(
        int node,
        GraphTraversalDirection direction
    ) => direction switch
    {
        GraphTraversalDirection.Forward => _outgoing[node],
        GraphTraversalDirection.Reverse => _incoming[node],
        _ => throw new ArgumentOutOfRangeException(nameof(direction)),
    };

    private sealed class StructuralCursor : IGraphEdgeCursor<int, int>
    {
        private readonly GraphExecutionScope _execution;
        private readonly bool _reverse;
        private readonly CoreCostEdge<TCost>[] _rows;
        private bool _disposed;

        private int _position;

        public StructuralCursor(
            CoreCostEdge<TCost>[] rows,
            bool reverse,
            GraphExecutionScope execution
        )
        {
            _rows = rows;
            _reverse = reverse;
            _execution = execution;
        }

        public ValueTask<GraphEdgeBatch<int, int>?> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _execution.Checkpoint(cancellationToken);

            if (_position == _rows.Length)
            {
                return ValueTask.FromResult<GraphEdgeBatch<int, int>?>(null);
            }

            var end = Math.Min(_rows.Length, _position + 64);
            var batch = new GraphEdgeBatch<int, int>(_execution, end - _position);

            try
            {
                while (_position < end)
                {
                    var edge = _rows[_position++];
                    batch.Append(
                        _reverse
                            ? edge.Source
                            : edge.Target,
                        edge.Id,
                        EdgeKind.Directed,
                        _reverse);
                }

                return ValueTask.FromResult<GraphEdgeBatch<int, int>?>(batch);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(GraphReadCleanup.Capture(batch, primary));

                throw;
            }
        }

        public ValueTask DisposeAsync()
        {
            _disposed = true;

            return ValueTask.CompletedTask;
        }
    }

    private sealed class CostCursor : IGraphCostEdgeCursor<int, int, TCost>
    {
        private readonly GraphExecutionScope _execution;
        private readonly bool _reverse;
        private readonly CoreCostEdge<TCost>[] _rows;
        private bool _disposed;

        private int _position;

        public CostCursor(
            CoreCostEdge<TCost>[] rows,
            bool reverse,
            GraphExecutionScope execution
        )
        {
            _rows = rows;
            _reverse = reverse;
            _execution = execution;
        }

        public ValueTask<GraphCostEdgeBatch<int, int, TCost>?> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _execution.Checkpoint(cancellationToken);

            if (_position == _rows.Length)
            {
                return ValueTask.FromResult<GraphCostEdgeBatch<int, int, TCost>?>(null);
            }

            var end = Math.Min(_rows.Length, _position + 64);
            var batch = new GraphCostEdgeBatch<int, int, TCost>(_execution, end - _position);

            try
            {
                while (_position < end)
                {
                    var edge = _rows[_position++];
                    batch.Append(
                        _reverse
                            ? edge.Source
                            : edge.Target,
                        edge.Id,
                        EdgeKind.Directed,
                        edge.Cost,
                        isReversed: _reverse);
                }

                return ValueTask.FromResult<GraphCostEdgeBatch<int, int, TCost>?>(batch);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(GraphReadCleanup.Capture(batch, primary));

                throw;
            }
        }

        public ValueTask DisposeAsync()
        {
            _disposed = true;

            return ValueTask.CompletedTask;
        }
    }
}
