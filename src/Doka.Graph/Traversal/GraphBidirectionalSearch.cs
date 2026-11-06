namespace Doka.Graph;

/// <summary>Finds exact static pair answers by completing whole layers on either end of one read view.</summary>
internal sealed class GraphBidirectionalSearch<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphExecutionScope _execution;
    private readonly bool _retainWitnesses;
    private readonly IGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;

    public GraphBidirectionalSearch(
        IGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        GraphExecutionScope execution,
        bool retainWitnesses
    )
    {
        _source = source;
        _execution = execution;
        _retainWitnesses = retainWitnesses;
    }

    /// <summary>Returns a proof and optional stable original-edge witness under the caller's shared scope.</summary>
    /// <param name="start">The source endpoint in the requested traversal direction.</param>
    /// <param name="target">The endpoint to prove reachable or unreachable.</param>
    /// <param name="direction">The direction followed from the source endpoint.</param>
    /// <param name="cancellationToken">The current demand token, also observed alongside the shared scope.</param>
    internal async ValueTask<Outcome> RunAsync(
        TNodeKey start,
        TNodeKey target,
        GraphTraversalDirection direction,
        CancellationToken cancellationToken
    )
    {
        var forward = new Side(_execution, _source.NodeComparer, _retainWitnesses);
        var backward = new Side(_execution, _source.NodeComparer, _retainWitnesses);
        GraphPath<TGraphKey, TNodeKey, TEdgeKey>? path = null;
        Exception? failure = null;
        var found = false;
        var best = int.MaxValue;
        var meeting = default(TNodeKey)!;

        try
        {
            _execution.Checkpoint(cancellationToken);
            forward.Seed(start);
            backward.Seed(target);
            var opposite = direction is GraphTraversalDirection.Forward
                ? GraphTraversalDirection.Reverse
                : GraphTraversalDirection.Forward;

            while (forward.Count != 0
                && backward.Count != 0)
            {
                _execution.Checkpoint(cancellationToken);
                var expandForward = forward.Count <= backward.Count;
                var active = expandForward
                    ? forward
                    : backward;

                var other = expandForward
                    ? backward
                    : forward;

                var layer = active.Count;

                for (var node = 0; node < layer; node++)
                {
                    var current = active.Begin();
                    var candidate = await ExpandAsync(
                            active,
                            other,
                            current,
                            expandForward
                                ? direction
                                : opposite,
                            cancellationToken)
                        .ConfigureAwait(false);

                    active.End();

                    if (candidate.Length < best)
                    {
                        best = candidate.Length;
                        meeting = candidate.Node;
                    }
                }

                active.Depth++;

                // WHY: Both discovered balls include every vertex through these completed radii.
                // Any shorter connection would already have met; stopping at an arbitrary first edge
                // instead would be incorrect when the two frontier sizes are unbalanced.
                if (best != int.MaxValue
                    && best <= (long)forward.Depth + backward.Depth)
                {
                    found = true;

                    break;
                }
            }

            if (best != int.MaxValue)
            {
                found = true;

                if (_retainWitnesses)
                {
                    path = Reconstruct(forward, backward, meeting, best, cancellationToken);
                }
            }

            _execution.Checkpoint(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = GraphReadCleanup.Capture(forward, failure);
        failure = GraphReadCleanup.Capture(backward, failure);

        if (failure is not null
            && path is not null)
        {
            var length = path.Count;
            path.Discard();
            failure = GraphReadCleanup.Release(_execution, length, failure);
        }

        GraphReadCleanup.Throw(failure);

        return new Outcome(found, path);
    }

    private async ValueTask<Meeting> ExpandAsync(
        Side active,
        Side other,
        Pending current,
        GraphTraversalDirection direction,
        CancellationToken cancellationToken
    )
    {
        var meeting = new Meeting(default!, int.MaxValue);
        IGraphEdgeCursor<TNodeKey, TEdgeKey>? cursor = null;
        GraphEdgeBatch<TNodeKey, TEdgeKey>? batch = null;
        Exception? failure = null;
        _execution.Retain(1);

        try
        {
            _execution.Checkpoint(cancellationToken);
            cursor = await _source
                .OpenEdgesAsync(current.Node, direction, _execution, cancellationToken)
                .ConfigureAwait(false);

            while ((batch = await cursor
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false)) is not null)
            {
                for (var index = 0; index < batch.Count; index++)
                {
                    _execution.Checkpoint(cancellationToken);
                    ref readonly var arc = ref batch[index];

                    if (!GraphArcRules.Admit(
                        _source.Rules,
                        _source.NodeComparer,
                        current.Node,
                        direction,
                        in arc,
                        _execution))
                    {
                        continue;
                    }

                    active.Discover(in arc, current);

                    if (other.TryDepth(arc.Neighbor, out var otherDepth))
                    {
                        active.TryDepth(arc.Neighbor, out var depth);
                        var length = checked(depth + otherDepth);

                        if (length < meeting.Length)
                        {
                            meeting = new Meeting(arc.Neighbor, length);
                        }
                    }
                }

                batch.Dispose();
                batch = null;
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = GraphReadCleanup.Capture(batch, failure);
        failure = await GraphReadCleanup
            .CaptureAsync(cursor, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(GraphReadCleanup.Release(_execution, 1, failure));

        return meeting;
    }

    private GraphPath<TGraphKey, TNodeKey, TEdgeKey> Reconstruct(
        Side forward,
        Side backward,
        TNodeKey meeting,
        int length,
        CancellationToken cancellationToken
    )
    {
        _execution.Retain(length);
        GraphStep<TGraphKey, TNodeKey, TEdgeKey>[]? steps = null;

        try
        {
            steps = new GraphStep<TGraphKey, TNodeKey, TEdgeKey>[length];
            var current = forward.Witness(meeting);
            var split = current.Depth;
            var index = split - 1;

            while (current.Parent >= 0)
            {
                _execution.Checkpoint(cancellationToken);
                var parent = forward.Witness(current.Parent);
                steps[index--] = new GraphStep<TGraphKey, TNodeKey, TEdgeKey>(
                    _source.Graph,
                    parent.Node,
                    current.Node,
                    current.Edge,
                    current.Kind,
                    current.Reversed);

                current = parent;
            }

            var first = current.Node;
            current = backward.Witness(meeting);
            index = split;

            while (current.Parent >= 0)
            {
                _execution.Checkpoint(cancellationToken);
                var parent = backward.Witness(current.Parent);
                steps[index++] = new GraphStep<TGraphKey, TNodeKey, TEdgeKey>(
                    _source.Graph,
                    current.Node,
                    parent.Node,
                    current.Edge,
                    current.Kind,
                    !current.Reversed);

                current = parent;
            }

            return new GraphPath<TGraphKey, TNodeKey, TEdgeKey>(
                new NodeReference<TGraphKey, TNodeKey>(_source.Graph, first),
                steps);
        }
        catch (Exception primary)
        {
            if (steps is not null)
            {
                Array.Clear(steps);
            }

            GraphReadCleanup.Throw(GraphReadCleanup.Release(_execution, length, primary));

            throw;
        }
    }

    internal readonly record struct Outcome(
        bool Found,
        GraphPath<TGraphKey, TNodeKey, TEdgeKey>? Path
    );

    private readonly record struct Meeting(
        TNodeKey Node,
        int Length
    );

    private readonly record struct Pending(
        TNodeKey Node,
        int Depth,
        int Witness
    );

    private readonly record struct WitnessRow(
        TNodeKey Node,
        int Depth,
        int Parent,
        TEdgeKey Edge,
        EdgeKind Kind,
        bool Reversed
    );

    /// <summary>Owns each map/frontier/witness record; Boolean searches allocate no predecessor arena.</summary>
    private sealed class Side : IDisposable
    {
        private readonly GraphExecutionScope _execution;
        private readonly Queue<Pending> _frontier = new();
        private readonly Dictionary<TNodeKey, int> _known;
        private readonly List<WitnessRow>? _witnesses;
        private int _frontierCapacity;
        private int _mapCapacity;
        private long _owned;
        private int _witnessCapacity;

        internal Side(
            GraphExecutionScope execution,
            IEqualityComparer<TNodeKey> comparer,
            bool witnesses
        )
        {
            _execution = execution;
            _known = new Dictionary<TNodeKey, int>(comparer);
            _witnesses = witnesses
                ? []
                : null;
        }

        internal int Count => _frontier.Count;
        internal int Depth { get; set; }

        public void Dispose()
        {
            _known.Clear();
            _witnesses?.Clear();
            _frontier.Clear();
            _execution.Observations?.ChangeCapacity(GraphObservationStorage.StructuralPairMap, _mapCapacity, 0);
            _execution.Observations?.ChangeCapacity(
                GraphObservationStorage.StructuralPairFrontier,
                _frontierCapacity,
                0);

            _execution.Observations?.ChangeCapacity(GraphObservationStorage.StructuralPairWitness, _witnessCapacity, 0);
            _mapCapacity = 0;
            _frontierCapacity = 0;
            _witnessCapacity = 0;
            var count = _owned;
            _owned = 0;
            _execution.Release(count);
        }

        internal void Seed(
            TNodeKey key
        ) => Add(key, 0, -1, default!, default, false);

        internal void Discover(
            in GraphArc<TNodeKey, TEdgeKey> arc,
            Pending parent
        )
        {
            if (!_known.ContainsKey(arc.Neighbor))
            {
                Add(arc.Neighbor, checked(parent.Depth + 1), parent.Witness, arc.EdgeKey, arc.Kind, arc.IsReversed);
            }
        }

        internal bool TryDepth(
            TNodeKey key,
            out int depth
        )
        {
            if (_known.TryGetValue(key, out var value))
            {
                depth = _witnesses is null
                    ? value
                    : _witnesses[value].Depth;

                return true;
            }

            depth = 0;

            return false;
        }

        internal Pending Begin() => _frontier.Dequeue();

        internal void End()
        {
            _owned--;
            _execution.Release(1);
        }

        internal WitnessRow Witness(
            TNodeKey key
        ) => _witnesses![_known[key]];

        internal WitnessRow Witness(
            int index
        ) => _witnesses![index];

        private void Add(
            TNodeKey key,
            int depth,
            int parent,
            TEdgeKey edge,
            EdgeKind kind,
            bool reversed
        )
        {
            var index = _witnesses?.Count ?? -1;
            Reserve();
            _known.Add(
                key,
                _witnesses is null
                    ? depth
                    : index);

            if (_witnesses is not null)
            {
                Reserve();
                _witnesses.Add(new WitnessRow(key, depth, parent, edge, kind, reversed));
            }

            Reserve();
            _frontier.Enqueue(new Pending(key, depth, index));

            if (_execution.Observations is { } observations)
            {
                var map = _known.EnsureCapacity(0);
                var frontier = _frontier.EnsureCapacity(0);
                var witnesses = _witnesses?.Capacity ?? 0;
                observations.ChangeCapacity(GraphObservationStorage.StructuralPairMap, _mapCapacity, map);
                observations.ChangeCapacity(
                    GraphObservationStorage.StructuralPairFrontier,
                    _frontierCapacity,
                    frontier);

                observations.ChangeCapacity(GraphObservationStorage.StructuralPairWitness, _witnessCapacity, witnesses);
                _mapCapacity = map;
                _frontierCapacity = frontier;
                _witnessCapacity = witnesses;
            }
        }

        private void Reserve()
        {
            _execution.Retain(1);
            _owned++;
        }
    }
}
