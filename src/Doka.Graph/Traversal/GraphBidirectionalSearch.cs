namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Finds exact static pair answers by completing whole layers on either end of one read view.</summary>
internal sealed partial class GraphBidirectionalSearch<TGraphKey, TNodeKey, TEdgeKey>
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

        GraphReadCleanup.Throw(Release(forward, backward, path, failure));

        return new Outcome(found, path);
    }

    /// <summary>Releases both sides and, after a failure, the retained witness path.</summary>
    private Exception? Release(
        Side forward,
        Side backward,
        GraphPath<TGraphKey, TNodeKey, TEdgeKey>? path,
        Exception? failure
    )
    {
        failure = GraphReadCleanup.Capture(forward, failure);
        failure = GraphReadCleanup.Capture(backward, failure);

        if (failure is not null
            && path is not null)
        {
            var length = path.Count;
            path.Discard();
            failure = GraphReadCleanup.Release(_execution, length, failure);
        }

        return failure;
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
}
