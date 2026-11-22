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

/// <summary>Declares complete original facts independently of the journey solver's semantic decisions.</summary>
internal readonly record struct JourneyTestEdge<TNodeKey>(
    int Key,
    TNodeKey Source,
    TNodeKey Target,
    TimeSpan? ConstantDuration = null,
    IGraphDurationContributionSource? DurationSource = null,
    IGraphJourneyAvailabilitySource? Availability = null,
    GraphEdgeAvailabilityRule? AvailabilityRule = null,
    EdgeKind Kind = EdgeKind.Directed,
    bool IsAdmitted = true
)
    where TNodeKey : notnull;

/// <summary>Reopens immutable true literal windows for any demand order without flattening recurrence.</summary>
internal sealed class JourneyLiteralAvailability : IGraphJourneyAvailabilitySource
{
    private readonly GraphJourneyTemporalRange[] _windows;

    internal JourneyLiteralAvailability(
        ReadOnlySpan<GraphJourneyTemporalRange> windows
    )
    {
        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        _windows = windows.ToArray();
    }

    internal int OpenCalls { get; private set; }

    internal int LiveCursors { get; private set; }

    public bool IsUnbounded => _windows is [{ IsUnbounded: true }];

    public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);
        OpenCalls++;
        LiveCursors++;

        return ValueTask.FromResult<IGraphJourneyAvailabilityCursor>(new Cursor(this, demand, execution));
    }

    private sealed class Cursor : IGraphJourneyAvailabilityCursor
    {
        private readonly GraphTickRange _demand;
        private readonly GraphExecutionScope _execution;
        private readonly JourneyLiteralAvailability _owner;
        private bool _disposed;
        private bool _omittedFuture;
        private int _position;

        internal Cursor(
            JourneyLiteralAvailability owner,
            GraphTickRange demand,
            GraphExecutionScope execution
        )
        {
            _owner = owner;
            _demand = demand;
            _execution = execution;
            Coverage = new GraphJourneyTemporalCoverage(demand, demand.StartInclusive, false);
        }

        public GraphJourneyTemporalCoverage Coverage { get; private set; }

        public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
            int maximumWindows,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWindows);
            _execution.Checkpoint(cancellationToken);
            GraphJourneyWindowBatch? batch = null;

            try
            {
                while (_position < _owner._windows.Length)
                {
                    _execution.Checkpoint(cancellationToken);
                    var window = _owner._windows[_position++];

                    if (!window.Overlaps(_demand))
                    {
                        _omittedFuture |= window.EndExclusive is not { } end || end > _demand.EndExclusive;

                        continue;
                    }

                    batch ??= new GraphJourneyWindowBatch(_execution, maximumWindows);
                    batch.Append(window.StartInclusive, window.EndExclusive);

                    if (batch.Count == maximumWindows)
                    {
                        break;
                    }
                }

                if (_position == _owner._windows.Length)
                {
                    Coverage = new GraphJourneyTemporalCoverage(_demand, _demand.EndExclusive, true, !_omittedFuture);
                }

                return ValueTask.FromResult(batch);
            }
            catch
            {
                batch?.Dispose();

                throw;
            }
        }

        public ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                _disposed = true;
                _owner.LiveCursors--;
            }

            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>Supplies fixed raw contributions without normalizing phase or replacing the duration owner.</summary>
internal sealed class JourneyLiteralDurations : IGraphDurationContributionSource
{
    private readonly GraphDurationContribution[] _contributions;

    internal JourneyLiteralDurations(
        ReadOnlySpan<GraphDurationContribution> contributions
    )
    {
        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        _contributions = contributions.ToArray();
    }

    internal int OpenCalls { get; private set; }

    internal int LiveCursors { get; private set; }

    public ValueTask<IGraphDurationContributionCursor> OpenAsync(
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);
        OpenCalls++;
        LiveCursors++;

        return ValueTask.FromResult<IGraphDurationContributionCursor>(new Cursor(this, demand, execution));
    }

    private sealed class Cursor : IGraphDurationContributionCursor
    {
        private readonly GraphTickRange _demand;
        private readonly GraphExecutionScope _execution;
        private readonly JourneyLiteralDurations _owner;
        private bool _disposed;
        private bool _omittedFuture;
        private int _position;

        internal Cursor(
            JourneyLiteralDurations owner,
            GraphTickRange demand,
            GraphExecutionScope execution
        )
        {
            _owner = owner;
            _demand = demand;
            _execution = execution;
            Coverage = new GraphJourneyTemporalCoverage(demand, demand.StartInclusive, false);
        }

        public GraphJourneyTemporalCoverage Coverage { get; private set; }

        public ValueTask<GraphDurationContributionBatch?> ReadAsync(
            int maximumContributions,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumContributions);
            _execution.Checkpoint(cancellationToken);
            GraphDurationContributionBatch? batch = null;

            try
            {
                while (_position < _owner._contributions.Length)
                {
                    _execution.Checkpoint(cancellationToken);
                    var contribution = _owner._contributions[_position++];

                    if (!contribution.Domain.Overlaps(_demand))
                    {
                        _omittedFuture |= contribution.Domain.EndExclusive is not { } end
                            || end > _demand.EndExclusive;

                        continue;
                    }

                    batch ??= new GraphDurationContributionBatch(_execution, maximumContributions);
                    batch.Append(
                        contribution.Domain.StartInclusive,
                        contribution.Domain.EndExclusive,
                        contribution.Function,
                        contribution.OriginShift);

                    if (batch.Count == maximumContributions)
                    {
                        break;
                    }
                }

                if (_position == _owner._contributions.Length)
                {
                    Coverage = new GraphJourneyTemporalCoverage(_demand, _demand.EndExclusive, true, !_omittedFuture);
                }

                return ValueTask.FromResult(batch);
            }
            catch
            {
                batch?.Dispose();

                throw;
            }
        }

        public ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                _disposed = true;
                _owner.LiveCursors--;
            }

            return ValueTask.CompletedTask;
        }
    }
}
