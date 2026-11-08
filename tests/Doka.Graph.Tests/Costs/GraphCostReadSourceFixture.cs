namespace Doka.Graph.Tests;

/// <summary>Supplies joined weighted projections and actual full nonnegative validation for core-only tests.</summary>
internal sealed class GraphCostReadSourceFixture<TNodeKey, TCost>
    : IGraphCostReadSource<string, TNodeKey, int, TCost>
    where TNodeKey : notnull
    where TCost : struct, IComparable<TCost>
{
    private readonly Dictionary<TNodeKey, TNodeKey> _canonical;
    private readonly IReadOnlyList<CostTestEdge<TNodeKey, TCost>> _edges;
    private readonly HashSet<TNodeKey> _excluded;
    private readonly GraphReadSourceFixture<TNodeKey> _structure;

    internal GraphCostReadSourceFixture(
        IReadOnlyList<TNodeKey> nodes,
        IReadOnlyList<CostTestEdge<TNodeKey, TCost>> edges,
        GraphRules? rules = null,
        IEqualityComparer<TNodeKey>? comparer = null
    )
    {
        var structural = new TestEdge<TNodeKey>[edges.Count];

        for (var index = 0; index < edges.Count; index++)
        {
            var edge = edges[index];
            structural[index] = new TestEdge<TNodeKey>(
                edge.Key,
                edge.Source,
                edge.Target,
                edge.Kind,
                edge.IsAdmitted);
        }

        _structure = new GraphReadSourceFixture<TNodeKey>(nodes, structural, rules, comparer);
        _canonical = new Dictionary<TNodeKey, TNodeKey>(_structure.NodeComparer);
        _excluded = new HashSet<TNodeKey>(_structure.NodeComparer);
        _edges = edges;

        // WHY: Read the indexed node input directly while constructing canonical fixture identities.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < nodes.Count; index++)
        {
            _canonical.Add(nodes[index], nodes[index]);
        }
    }

    internal int BatchSize { get; init; } = 2;

    internal bool ChargeInSource { get; init; }

    internal Action<GraphExecutionScope>? BeforeQualification { get; init; }

    internal Action<GraphExecutionScope>? BeforeRead { get; init; }

    internal Func<CancellationToken, ValueTask>? OpenPause { get; init; }

    internal Func<CancellationToken, ValueTask>? ReadPause { get; init; }

    internal Func<ValueTask>? DisposePause { get; init; }

    internal Action<GraphExecutionScope>? OnDispose { get; init; }

    internal Exception? OpenFailure { get; init; }

    internal Exception? ReadFailure { get; init; }

    internal Exception? DisposeFailure { get; init; }

    internal Exception? QualificationDisposeFailure { get; init; }

    internal Func<ValueTask>? QualificationDisposePause { get; init; }

    internal int QualificationDisposeCalls { get; private set; }

    internal int QualificationCalls { get; private set; }

    internal int QualificationExaminations { get; private set; }

    internal int CostOpenCalls { get; private set; }

    internal int CostReadCalls { get; private set; }

    internal int CostDisposeCalls { get; private set; }

    internal int ProjectedRows { get; private set; }

    internal int LargestBatch { get; private set; }

    internal int InspectCalls => _structure.InspectCalls;

    internal int StructuralOpenCalls => _structure.OpenCalls;

    internal int LiveCursors { get; private set; }

    internal bool ReaderOpen { get; private set; }

    internal GraphExecutionScope? LastExecution { get; private set; }

    public GraphReference<string> Graph => _structure.Graph;

    public GraphRules Rules => _structure.Rules;

    public IEqualityComparer<TNodeKey> NodeComparer => _structure.NodeComparer;

    public IEqualityComparer<int> EdgeComparer => _structure.EdgeComparer;

    public ValueTask<GraphNodeInspection<TNodeKey>> InspectNodeAsync(
        TNodeKey key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        AssertClosedReader();
        LastExecution = execution;

        return _structure.InspectNodeAsync(key, execution, cancellationToken);
    }

    public ValueTask<IGraphEdgeCursor<TNodeKey, int>> OpenEdgesAsync(
        TNodeKey canonicalNode,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        AssertClosedReader();

        return _structure.OpenEdgesAsync(canonicalNode, direction, execution, cancellationToken);
    }

    public async ValueTask EnsureCostContractAsync(
        TNodeKey source,
        TNodeKey target,
        GraphTraversalDirection direction,
        GraphCostQualification qualification,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        AssertClosedReader();
        QualificationCalls++;
        var resource = QualificationDisposeFailure is not null || QualificationDisposePause is not null
            ? new QualificationResource(this)
            : null;

        Exception? failure = null;

        try
        {
            BeforeQualification?.Invoke(execution);

            // WHY: Qualify indexed edges in order with a transition charge and cancellation check per edge.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _edges.Count; index++)
            {
                execution.AcquireTransition();
                cancellationToken.ThrowIfCancellationRequested();
                QualificationExaminations++;
                var edge = _edges[index];

                if (!edge.IsAdmitted
                    || _excluded.Contains(edge.Source)
                    || _excluded.Contains(edge.Target))
                {
                    continue;
                }

                if (!edge.HasCost)
                {
                    throw new GraphCostContractException(GraphCostFailureReason.MissingValue);
                }

                if (edge.Cost.CompareTo(default) < 0)
                {
                    throw new GraphCostContractException(GraphCostFailureReason.NegativeValue);
                }
            }

            execution.Checkpoint(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(await qualification.CloseAsync(resource, failure));
    }

    public async ValueTask<IGraphCostEdgeCursor<TNodeKey, int, TCost>> OpenCostEdgesAsync(
        TNodeKey canonicalNode,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        AssertClosedReader();
        execution.Checkpoint(cancellationToken);
        CostOpenCalls++;

        if (OpenPause is { } pause)
        {
            await pause(cancellationToken);
        }

        execution.Checkpoint(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        if (OpenFailure is { } failure)
        {
            throw failure;
        }

        LiveCursors++;

        return new Cursor(this, canonicalNode, direction, execution);
    }

    internal void Exclude(
        TNodeKey node
    )
    {
        _excluded.Add(node);
        _structure.Exclude(node);
    }

    private bool TryOrient(
        TNodeKey current,
        GraphTraversalDirection direction,
        in CostTestEdge<TNodeKey, TCost> edge,
        out TNodeKey neighbor,
        out bool reversed
    )
    {
        var source = _canonical[edge.Source];
        var target = _canonical[edge.Target];

        if ((edge.Kind is EdgeKind.Undirected && NodeComparer.Equals(current, source))
            || (edge.Kind is EdgeKind.Directed
                && direction is GraphTraversalDirection.Forward
                && NodeComparer.Equals(current, source)))
        {
            neighbor = target;
            reversed = false;

            return true;
        }

        if ((edge.Kind is EdgeKind.Undirected && NodeComparer.Equals(current, target))
            || (edge.Kind is EdgeKind.Directed
                && direction is GraphTraversalDirection.Reverse
                && NodeComparer.Equals(current, target)))
        {
            neighbor = source;
            reversed = true;

            return true;
        }

        neighbor = default!;
        reversed = false;

        return false;
    }

    private void AssertClosedReader()
    {
        if (ReaderOpen)
        {
            throw new InvalidOperationException("A dependent weighted read observed an open native reader.");
        }
    }

    private sealed class QualificationResource : IAsyncDisposable
    {
        private readonly GraphCostReadSourceFixture<TNodeKey, TCost> _owner;

        public QualificationResource(
            GraphCostReadSourceFixture<TNodeKey, TCost> owner
        )
        {
            _owner = owner;
        }

        public async ValueTask DisposeAsync()
        {
            _owner.QualificationDisposeCalls++;

            if (_owner.QualificationDisposePause is { } pause)
            {
                await pause();
            }

            if (_owner.QualificationDisposeFailure is { } failure)
            {
                throw failure;
            }
        }
    }

    private sealed class Cursor : IGraphCostEdgeCursor<TNodeKey, int, TCost>
    {
        private readonly GraphTraversalDirection _direction;
        private readonly GraphExecutionScope _execution;
        private readonly TNodeKey _node;
        private readonly GraphCostReadSourceFixture<TNodeKey, TCost> _owner;
        private bool _disposed;
        private int _edge;

        internal Cursor(
            GraphCostReadSourceFixture<TNodeKey, TCost> owner,
            TNodeKey node,
            GraphTraversalDirection direction,
            GraphExecutionScope execution
        )
        {
            _owner = owner;
            _node = node;
            _direction = direction;
            _execution = execution;
        }

        public async ValueTask<GraphCostEdgeBatch<TNodeKey, int, TCost>?> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _owner.AssertClosedReader();
            _execution.Checkpoint(cancellationToken);
            _owner.CostReadCalls++;
            _owner.BeforeRead?.Invoke(_execution);

            if (_owner.ReadPause is { } pause)
            {
                await pause(cancellationToken);
            }

            _execution.Checkpoint(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            if (_owner.ReadFailure is { } failure)
            {
                throw failure;
            }

            GraphCostEdgeBatch<TNodeKey, int, TCost>? batch = null;
            _owner.ReaderOpen = true;

            try
            {
                while (_edge < _owner._edges.Count)
                {
                    var edge = _owner._edges[_edge++];

                    if (!_owner.TryOrient(_node, _direction, in edge, out var neighbor, out var reversed))
                    {
                        continue;
                    }

                    batch ??= new GraphCostEdgeBatch<TNodeKey, int, TCost>(_execution, _owner.BatchSize);

                    if (_owner.ChargeInSource)
                    {
                        _execution.AcquireTransition();
                    }

                    batch.Append(
                        neighbor,
                        edge.Key,
                        edge.Kind,
                        edge.Cost,
                        edge.HasCost,
                        reversed,
                        !_owner._excluded.Contains(neighbor),
                        edge.IsAdmitted,
                        _owner.ChargeInSource);

                    _owner.ProjectedRows++;

                    if (batch.Count == _owner.BatchSize)
                    {
                        break;
                    }
                }

                _owner.LargestBatch = Math.Max(_owner.LargestBatch, batch?.Count ?? 0);

                return batch;
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(GraphReadCleanup.Capture(batch, primary));

                throw;
            }
            finally
            {
                _owner.ReaderOpen = false;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _owner.AssertClosedReader();
            _owner.CostDisposeCalls++;

            try
            {
                _owner.OnDispose?.Invoke(_execution);

                if (_owner.DisposePause is { } pause)
                {
                    await pause();
                }
            }
            finally
            {
                _owner.LiveCursors--;
            }

            if (_owner.DisposeFailure is { } failure)
            {
                throw failure;
            }
        }
    }
}

/// <summary>Records independently declared original-edge facts used by weighted fixtures and oracles.</summary>
internal readonly record struct CostTestEdge<TNodeKey, TCost>(
    int Key,
    TNodeKey Source,
    TNodeKey Target,
    TCost Cost,
    bool HasCost = true,
    EdgeKind Kind = EdgeKind.Directed,
    bool IsAdmitted = true
)
    where TNodeKey : notnull
    where TCost : struct;
