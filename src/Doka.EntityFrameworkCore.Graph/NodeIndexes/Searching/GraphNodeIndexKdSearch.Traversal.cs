namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphNodeIndexKdSearch<TGraphKey, TNodeKey>
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private async IAsyncEnumerable<GraphKdMatch<TGraphKey, TNodeKey>> ReadRange(
        double[] lower,
        double[] upper,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await _store
            .RequireGenerationAsync(_generation.Generation, cancellationToken)
            .ConfigureAwait(false);

        using var window = new Window(this);
        var frontier = new PriorityQueue<RangePending, long>();
        _execution.Retain(3, GraphRetainedRole.Scratch);
        long retained = 3;
        long visited = 0;

        try
        {
            await Enqueue(_generation.Root, cancellationToken)
                .ConfigureAwait(false);

            while (frontier.TryDequeue(out var pending, out _))
            {
                _execution.Checkpoint(cancellationToken);
                _execution.Release(1, GraphRetainedRole.Scratch);
                retained--;
                var node = pending.Node;

                if (pending.Point)
                {
                    yield return new GraphKdMatch<TGraphKey, TNodeKey>(Reference(node), node.Coordinates, null);

                    continue;
                }

                var included = true;

                // WHY: Point membership uses every inclusive axis while subtree pruning uses its split axis.
                for (var axis = 0; axis < _dimensions; axis++)
                {
                    if (node.Coordinates.Span[axis] < lower[axis]
                        || node.Coordinates.Span[axis] > upper[axis])
                    {
                        included = false;
                        break;
                    }
                }

                if (included)
                {
                    Retain();
                    frontier.Enqueue(new RangePending(node, true), node.NodeRank);
                }

                if (lower[node.SplitAxis] <= node.SplitValue)
                {
                    await Enqueue(node.Left, cancellationToken)
                        .ConfigureAwait(false);
                }

                if (upper[node.SplitAxis] >= node.SplitValue)
                {
                    await Enqueue(node.Right, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
        finally
        {
            // WHY: Subtree bounds preserve node order without retaining and sorting the full match set.
            _execution.Release(retained, GraphRetainedRole.Scratch);
        }

        // WHY: Absent children return before the first await, so most calls complete synchronously. Measured on .NET
        // 10.0.15 (Release, 200,000 calls): a synchronously completing async ValueTask allocates 0 B per call against
        // 72 B for Task.
        async ValueTask Enqueue(
            long? ordinal,
            CancellationToken operationCancellationToken
        )
        {
            if (ordinal is not { } present)
            {
                return;
            }

            _execution.Checkpoint(operationCancellationToken);

            if (++visited > _generation.Count)
            {
                throw Invalid("A persisted spatial tree repeats nodes or exceeds its generation count.");
            }

            _execution.AcquireTransition();
            Retain();

            // WHY: The traversal awaits every Enqueue call before its window is disposed.
            // ReSharper disable once AccessToDisposedClosure
            var node = await window
                    .ReadAsync(present, operationCancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invalid("A persisted spatial child is missing.");

            ValidateNode(node);
            frontier.Enqueue(new RangePending(node, false), node.MinimumNodeRank);
        }

        void Retain()
        {
            _execution.Retain(1, GraphRetainedRole.Scratch);

            // WHY: This synchronous local helper updates the enclosing traversal ownership ledger.
            // ReSharper disable once AccessToModifiedClosure
            retained++;
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private async IAsyncEnumerable<GraphKdMatch<TGraphKey, TNodeKey>> Search(
        double[] origin,
        double? radius,
        bool single,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await _store
            .RequireGenerationAsync(_generation.Generation, cancellationToken)
            .ConfigureAwait(false);

        using var window = new Window(this);
        var frontier = new PriorityQueue<long, (double Lower, long Ordinal)>();
        var matches = new PriorityQueue<Candidate, Candidate>(
            Comparer<Candidate>.Create((left, right) =>
            {
                var comparison = GraphKdDistance.Compare(
                    origin,
                    left.Node.Coordinates.Span,
                    left.Bounds,
                    right.Node.Coordinates.Span,
                    right.Bounds);

                return comparison is 0
                    ? _nodeOrder.Compare(Reference(left.Node), Reference(right.Node))
                    : comparison;
            }));

        // WHY: Retain the captured origin and one working row while native reads expand into queued work.
        _execution.Retain(2, GraphRetainedRole.Scratch);
        long retained = 2;
        long visited = 0;

        try
        {
            Enqueue(_generation.Root, 0);

            while (frontier.Count > 0
                || matches.Count > 0)
            {
                _execution.Checkpoint(cancellationToken);
                var hasMatch = matches.TryPeek(out var candidate, out _);

                // WHY: Expand every subtree whose conservative lower bound could beat or tie the next result.
                if (hasMatch
                    && (!frontier.TryPeek(out _, out var lower) || lower.Lower > candidate.Bounds.Upper))
                {
                    matches.Dequeue();
                    Release();

                    yield return new GraphKdMatch<TGraphKey, TNodeKey>(
                        Reference(candidate.Node),
                        candidate.Node.Coordinates,
                        GraphKdDistance.Display(origin, candidate.Node.Coordinates.Span));

                    continue;
                }

                frontier.TryDequeue(out var ordinal, out var bound);
                Release();
                _execution.AcquireTransition();

                if (++visited > _generation.Count)
                {
                    throw Invalid("A persisted spatial tree repeats nodes or exceeds its generation count.");
                }

                var node = await window
                        .ReadAsync(ordinal, cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw Invalid("A persisted spatial child is missing.");

                ValidateNode(node);
                var distance = GraphKdDistance.Measure(origin, node.Coordinates.Span);

                if (radius is not { } limit
                    || GraphKdDistance.WithinRadius(origin, node.Coordinates.Span, distance, limit))
                {
                    var match = new Candidate(node, distance);

                    if (single && hasMatch)
                    {
                        // WHY: Only the best candidate can be returned. Keep comparing exact distances and
                        // identities even when every point has the same coordinates.
                        if (matches.Comparer.Compare(match, candidate) < 0)
                        {
                            matches.DequeueEnqueue(match, match);
                        }
                    }
                    else
                    {
                        _execution.Retain(1, GraphRetainedRole.Scratch);
                        retained++;
                        matches.Enqueue(match, match);
                    }
                }

                var below = origin[node.SplitAxis] <= node.SplitValue;
                Enqueue(
                    below
                        ? node.Left
                        : node.Right,
                    bound.Lower);

                if (radius is not { } finite
                    || GraphKdDistance.PlaneWithinRadius(origin[node.SplitAxis], node.SplitValue, finite))
                {
                    Enqueue(
                        below
                            ? node.Right
                            : node.Left,
                        Math.Max(
                            bound.Lower,
                            GraphKdDistance.Axis(origin[node.SplitAxis], node.SplitValue)
                                .Lower));
                }
            }
        }
        finally
        {
            // WHY: Failed reads and early consumer disposal release pending work without cancelling cleanup.
            _execution.Release(retained, GraphRetainedRole.Scratch);
        }

        void Enqueue(
            long? ordinal,
            double lower
        )
        {
            if (ordinal is { } present)
            {
                _execution.Retain(1, GraphRetainedRole.Scratch);
                retained++;

                // WHY: Equal lower bounds visit nearby persisted ordinals together without skipping ties.
                frontier.Enqueue(present, (lower, present));
            }
        }

        void Release()
        {
            _execution.Release(1, GraphRetainedRole.Scratch);
            retained--;
        }
    }

    private readonly struct RangePending
    {
        internal RangePending(
            GraphNodeIndexStoredNode<TNodeKey> node,
            bool point
        )
        {
            Node = node;
            Point = point;
        }

        internal GraphNodeIndexStoredNode<TNodeKey> Node { get; }
        internal bool Point { get; }
    }

    private readonly struct Candidate
    {
        internal Candidate(
            GraphNodeIndexStoredNode<TNodeKey> node,
            GraphKdDistance.Bounds bounds
        )
        {
            Node = node;
            Bounds = bounds;
        }

        internal GraphNodeIndexStoredNode<TNodeKey> Node { get; }
        internal GraphKdDistance.Bounds Bounds { get; }
    }
}
