namespace Doka.Graph.Tests;

/// <summary>Owns one complete finite literal definition; it establishes no database/provider qualification.</summary>
internal sealed class GraphJourneyReadSourceFixture<TNodeKey> : IGraphJourneyReadSource<string, TNodeKey, int>
    where TNodeKey : notnull
{
    private readonly JourneyTestEdge<TNodeKey>[] _edges;
    private readonly Dictionary<TNodeKey, GraphJourneyNodeFacts<TNodeKey>> _nodes;
    private readonly GraphReadSourceFixture<TNodeKey> _structural;

    internal GraphJourneyReadSourceFixture(
        IReadOnlyList<GraphJourneyNodeFacts<TNodeKey>> nodes,
        IReadOnlyList<JourneyTestEdge<TNodeKey>> edges,
        GraphRules? rules = null,
        IEqualityComparer<TNodeKey>? comparer = null,
        IEqualityComparer<int>? edgeComparer = null
    )
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(edges);
        var equality = comparer ?? EqualityComparer<TNodeKey>.Default;
        _nodes = new Dictionary<TNodeKey, GraphJourneyNodeFacts<TNodeKey>>(equality);
        var keys = new TNodeKey[nodes.Count];
        var structuralEdges = new TestEdge<TNodeKey>[edges.Count];
        _edges = new JourneyTestEdge<TNodeKey>[edges.Count];
        var invariant = true;

        for (var index = 0; index < nodes.Count; index++)
        {
            var facts = nodes[index];
            keys[index] = facts.Inspection.CanonicalKey;
            _nodes.Add(keys[index], facts);
            invariant &= facts.Availability is null || facts.Availability.IsUnbounded;
        }

        for (var index = 0; index < edges.Count; index++)
        {
            var edge = edges[index];

            if (!_nodes.ContainsKey(edge.Source)
                || !_nodes.ContainsKey(edge.Target))
            {
                throw new ArgumentException("A finite literal original must reference declared population nodes.");
            }

            _edges[index] = edge;
            structuralEdges[index] = new TestEdge<TNodeKey>(
                edge.Key,
                edge.Source,
                edge.Target,
                edge.Kind,
                edge.IsAdmitted);

            invariant &= edge is { ConstantDuration: not null, DurationSource: null }
                && (edge.Availability is null || edge.Availability.IsUnbounded);
        }

        _structural = new GraphReadSourceFixture<TNodeKey>(keys, structuralEdges, rules, equality, edgeComparer);

        for (var index = 0; index < nodes.Count; index++)
        {
            if (!nodes[index].Inspection.IsAdmitted)
            {
                _structural.Exclude(keys[index]);
            }
        }

        // WHY: Inspect the entire immutable declaration, including unread nodes and later edge batches.
        IsTimeTranslationInvariant = invariant;
    }

    internal int BatchSize { get; init; } = 2;

    internal int JourneyInspectCalls { get; private set; }

    internal int JourneyOpenCalls { get; private set; }

    internal int JourneyReadCalls { get; private set; }

    internal int JourneyDisposeCalls { get; private set; }

    internal int LiveJourneyCursors { get; private set; }

    internal bool ReaderOpen { get; private set; }

    internal Action? BeforeJourneyRead { get; init; }

    internal Exception? JourneyReadFailure { get; init; }

    internal Exception? JourneyDisposeFailure { get; init; }

    internal GraphExecutionScope? LastExecution { get; private set; }

    public GraphReference<string> Graph => _structural.Graph;

    public GraphRules Rules => _structural.Rules;

    public IEqualityComparer<TNodeKey> NodeComparer => _structural.NodeComparer;

    public IEqualityComparer<int> EdgeComparer => _structural.EdgeComparer;

    public bool IsTimeTranslationInvariant { get; }

    public ValueTask<GraphNodeInspection<TNodeKey>> InspectNodeAsync(
        TNodeKey key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => _structural.InspectNodeAsync(key, execution, cancellationToken);

    public ValueTask<IGraphEdgeCursor<TNodeKey, int>> OpenEdgesAsync(
        TNodeKey canonicalNode,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => _structural.OpenEdgesAsync(canonicalNode, direction, execution, cancellationToken);

    public ValueTask<GraphJourneyNodeFacts<TNodeKey>> InspectJourneyNodeAsync(
        TNodeKey key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        EnsureClosed();
        execution.Checkpoint(cancellationToken);
        JourneyInspectCalls++;
        LastExecution = execution;

        return ValueTask.FromResult(
            _nodes.TryGetValue(key, out var facts)
                ? facts
                : default);
    }

    public ValueTask<IGraphJourneyEdgeCursor<TNodeKey, int>> OpenJourneyEdgesAsync(
        TNodeKey canonicalNode,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        EnsureClosed();
        execution.Checkpoint(cancellationToken);

        if (direction is not (GraphTraversalDirection.Forward or GraphTraversalDirection.Reverse))
        {
            throw new ArgumentOutOfRangeException(nameof(direction));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(BatchSize);
        JourneyOpenCalls++;
        LiveJourneyCursors++;
        LastExecution = execution;

        return ValueTask.FromResult<IGraphJourneyEdgeCursor<TNodeKey, int>>(
            new Cursor(this, canonicalNode, direction, execution));
    }

    internal static GraphJourneyNodeFacts<TNodeKey> Node(
        TNodeKey key,
        IGraphJourneyAvailabilitySource? availability = null,
        TimeSpan? minimumTransfer = null,
        TimeSpan? maximumStay = null,
        bool isAdmitted = true
    ) => new(new GraphNodeInspection<TNodeKey>(key, isAdmitted), availability, minimumTransfer, maximumStay);

    private void EnsureClosed()
    {
        if (ReaderOpen)
        {
            throw new InvalidOperationException("A temporal dependent read encountered an open source reader.");
        }
    }

    private sealed class Cursor : IGraphJourneyEdgeCursor<TNodeKey, int>
    {
        private readonly TNodeKey _current;
        private readonly GraphTraversalDirection _direction;
        private readonly GraphExecutionScope _execution;
        private readonly GraphJourneyReadSourceFixture<TNodeKey> _owner;
        private bool _disposed;
        private int _position;

        internal Cursor(
            GraphJourneyReadSourceFixture<TNodeKey> owner,
            TNodeKey current,
            GraphTraversalDirection direction,
            GraphExecutionScope execution
        )
        {
            _owner = owner;
            _current = current;
            _direction = direction;
            _execution = execution;
        }

        public ValueTask<GraphJourneyEdgeBatch<TNodeKey, int>?> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _owner.EnsureClosed();
            _execution.Checkpoint(cancellationToken);
            _owner.JourneyReadCalls++;
            _owner.BeforeJourneyRead?.Invoke();
            _execution.Checkpoint(cancellationToken);

            if (_owner.JourneyReadFailure is { } failure)
            {
                throw failure;
            }

            GraphJourneyEdgeBatch<TNodeKey, int>? batch = null;
            _owner.ReaderOpen = true;

            try
            {
                while (_position < _owner._edges.Length)
                {
                    var edge = _owner._edges[_position++];
                    var from = _owner._nodes[edge.Source].Inspection.CanonicalKey;
                    var to = _owner._nodes[edge.Target].Inspection.CanonicalKey;
                    var reversed = _owner.NodeComparer.Equals(_current, to)
                        && (edge.Kind is EdgeKind.Undirected || _direction is GraphTraversalDirection.Reverse);

                    var forward = _owner.NodeComparer.Equals(_current, from)
                        && (edge.Kind is EdgeKind.Undirected || _direction is GraphTraversalDirection.Forward);

                    if (!forward
                        && !reversed)
                    {
                        continue;
                    }

                    reversed &= !forward;
                    var neighbor = reversed
                        ? from
                        : to;

                    var target = _owner._nodes[neighbor];
                    batch ??= new GraphJourneyEdgeBatch<TNodeKey, int>(_execution, _owner.BatchSize);
                    batch.Append(
                        neighbor,
                        edge.Key,
                        edge.Kind,
                        reversed,
                        target.Inspection.IsAdmitted,
                        edge.IsAdmitted,
                        target,
                        edge.ConstantDuration,
                        edge.DurationSource,
                        edge.Availability,
                        edge.AvailabilityRule);

                    if (batch.Count == _owner.BatchSize)
                    {
                        break;
                    }
                }

                return ValueTask.FromResult(batch);
            }
            catch
            {
                batch?.Dispose();

                throw;
            }
            finally
            {
                _owner.ReaderOpen = false;
            }
        }

        public ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                _disposed = true;
                _owner.EnsureClosed();
                _owner.JourneyDisposeCalls++;
                _owner.LiveJourneyCursors--;

                if (_owner.JourneyDisposeFailure is { } failure)
                {
                    throw failure;
                }
            }

            return ValueTask.CompletedTask;
        }
    }
}
