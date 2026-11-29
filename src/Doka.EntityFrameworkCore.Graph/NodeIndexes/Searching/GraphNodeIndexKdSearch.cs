namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Searches captured persistent tree nodes without rebuilding a process index.</summary>
internal sealed class GraphNodeIndexKdSearch<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    private readonly int _dimensions;
    private readonly GraphExecutionScope _execution;
    private readonly GraphNodeIndexStoredGeneration _generation;
    private readonly GraphReference<TGraphKey> _graph;
    private readonly IComparer<NodeReference<TGraphKey, TNodeKey>> _nodeOrder;
    private readonly GraphNodeIndexGenerationStore<TNodeKey> _store;

    internal GraphNodeIndexKdSearch(
        GraphNodeIndexGenerationStore<TNodeKey> store,
        GraphNodeIndexStoredGeneration generation,
        GraphReference<TGraphKey> graph,
        int dimensions,
        IComparer<NodeReference<TGraphKey, TNodeKey>> nodeOrder,
        GraphExecutionScope execution
    )
    {
        _store = store;
        _generation = generation;
        _graph = graph;
        _dimensions = dimensions;
        _nodeOrder = nodeOrder;
        _execution = execution;
    }

    /// <summary>Returns the requested nearest matches in exact distance and complete identity order.</summary>
    internal async ValueTask<IReadOnlyList<GraphKdMatch<TGraphKey, TNodeKey>>> NearestAsync(
        ReadOnlyMemory<double> point,
        int count,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var origin = Capture(point);
        var result = new List<GraphKdMatch<TGraphKey, TNodeKey>>();
        long retained = 0;

        try
        {
            if (count is 0)
            {
                _execution.Checkpoint(cancellationToken);

                return result.AsReadOnly();
            }

            // WHY: Factory and read-demand tokens are identical, avoiding a linked cancellation source.
            // ReSharper disable once RedundantWithCancellation
            await foreach (var match in Search(origin, null, cancellationToken)
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                _execution.Retain(1, GraphRetainedRole.ProjectionRow);
                retained++;
                result.Add(match);

                if (result.Count == count)
                {
                    break;
                }
            }

            return result.AsReadOnly();
        }
        finally
        {
            _execution.Release(retained, GraphRetainedRole.ProjectionRow);
        }
    }

    /// <summary>Streams inclusive radius matches with exact binary-coordinate distance ordering.</summary>
    internal IAsyncEnumerable<GraphKdMatch<TGraphKey, TNodeKey>> RadiusAsync(
        ReadOnlyMemory<double> point,
        double radius,
        CancellationToken cancellationToken
    )
    {
        if (!double.IsFinite(radius)
            || radius < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(radius));
        }

        return Search(Capture(point), radius, cancellationToken);
    }

    /// <summary>Captures inclusive box coordinates before opening a native ordered row stream.</summary>
    internal IAsyncEnumerable<GraphKdMatch<TGraphKey, TNodeKey>> RangeAsync(
        ReadOnlyMemory<double> lower,
        ReadOnlyMemory<double> upper,
        CancellationToken cancellationToken
    )
    {
        var minimum = Capture(lower);
        var maximum = Capture(upper);

        // WHY: Bounds must be coherent before a deferred stream can touch its borrowed session.
        for (var axis = 0; axis < _dimensions; axis++)
        {
            if (minimum[axis] > maximum[axis])
            {
                throw new ArgumentException("A spatial lower boundary exceeds its upper boundary.", nameof(lower));
            }
        }

        return ReadRange(minimum, maximum, cancellationToken);
    }

    /// <summary>Streams flat captured structure in stable generation ordinal order.</summary>
    internal async IAsyncEnumerable<GraphNodeIndexStoredNode<TNodeKey>> InspectAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await _store
            .RequireGenerationAsync(_generation.Generation, cancellationToken)
            .ConfigureAwait(false);

        var rows = _store
            .QueryNodes(_generation.Generation)
            .OrderBy(row => EF.Property<long>(row, "Ordinal"));

        _execution.Retain(1, GraphRetainedRole.SourceCursor);

        try
        {
            await foreach (var row in rows
                .AsAsyncEnumerable()
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                _execution.Checkpoint(cancellationToken);
                _execution.AcquireTransition();

                yield return _store.CaptureNode(row);
            }
        }
        finally
        {
            _execution.Release(1, GraphRetainedRole.SourceCursor);
        }
    }

    private async IAsyncEnumerable<GraphKdMatch<TGraphKey, TNodeKey>> ReadRange(
        double[] lower,
        double[] upper,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await _store
            .RequireGenerationAsync(_generation.Generation, cancellationToken)
            .ConfigureAwait(false);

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
            var node = await _store
                    .ReadNodeAsync(_generation.Generation, present, operationCancellationToken)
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

    private async IAsyncEnumerable<GraphKdMatch<TGraphKey, TNodeKey>> Search(
        double[] origin,
        double? radius,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await _store
            .RequireGenerationAsync(_generation.Generation, cancellationToken)
            .ConfigureAwait(false);

        var frontier = new PriorityQueue<long, double>();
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
                if (hasMatch && (!frontier.TryPeek(out _, out var lower) || lower > candidate.Bounds.Upper))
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

                var node = await _store
                        .ReadNodeAsync(_generation.Generation, ordinal, cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw Invalid("A persisted spatial child is missing.");

                ValidateNode(node);
                var distance = GraphKdDistance.Measure(origin, node.Coordinates.Span);

                if (radius is not { } limit
                    || GraphKdDistance.WithinRadius(origin, node.Coordinates.Span, distance, limit))
                {
                    _execution.Retain(1, GraphRetainedRole.Scratch);
                    retained++;
                    var match = new Candidate(node, distance);
                    matches.Enqueue(match, match);
                }

                var below = origin[node.SplitAxis] <= node.SplitValue;
                Enqueue(
                    below
                        ? node.Left
                        : node.Right,
                    bound);

                if (radius is not { } finite
                    || GraphKdDistance.PlaneWithinRadius(origin[node.SplitAxis], node.SplitValue, finite))
                {
                    Enqueue(
                        below
                            ? node.Right
                            : node.Left,
                        Math.Max(
                            bound,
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
                frontier.Enqueue(present, lower);
            }
        }

        void Release()
        {
            _execution.Release(1, GraphRetainedRole.Scratch);
            retained--;
        }
    }

    private double[] Capture(
        ReadOnlyMemory<double> point
    )
    {
        if (point.Length != _dimensions)
        {
            throw new ArgumentException("Spatial coordinates require the declared dimension count.", nameof(point));
        }

        GraphKdDistance.Validate(point.Span);

        return point.ToArray();
    }

    private void ValidateNode(
        GraphNodeIndexStoredNode<TNodeKey> node
    )
    {
        if (node.Coordinates.Length != _dimensions
            || (uint)node.SplitAxis >= (uint)_dimensions

            // WHY: A persisted split value must equal its coordinate exactly; a tolerance would admit a corrupt node.
            // ReSharper disable once CompareOfFloatsByEqualityOperator
            || node.SplitValue != node.Coordinates.Span[node.SplitAxis]
            || node.MinimumNodeRank > node.NodeRank)
        {
            throw Invalid("A persisted spatial node has an invalid split or dimension count.");
        }

        GraphKdDistance.Validate(node.Coordinates.Span);
    }

    private NodeReference<TGraphKey, TNodeKey> Reference(
        GraphNodeIndexStoredNode<TNodeKey> node
    ) => new(_graph, node.Key);

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.InvalidRequest, message);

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
