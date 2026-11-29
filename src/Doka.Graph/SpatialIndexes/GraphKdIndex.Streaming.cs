namespace Doka.Graph;

public sealed partial class GraphKdIndex<TGraphKey, TNodeKey>
{
    /// <summary>Streams inclusive radius matches in exact distance order without an eager match list.</summary>
    /// <param name="point">The finite query coordinates, captured before returning.</param>
    /// <param name="radius">The inclusive finite nonnegative radius.</param>
    /// <param name="options">The execution limits, measured from first enumeration demand.</param>
    /// <param name="cancellationToken">Cancels traversal and subsequent enumeration demands.</param>
    /// <returns>A deferred exact-distance-ordered match sequence.</returns>
    public IEnumerable<GraphKdMatch<TGraphKey, TNodeKey>> EnumerateRadius(
        ReadOnlyMemory<double> point,
        double radius,
        GraphQueryOptions options,
        CancellationToken cancellationToken
    )
    {
        ValidateDimensions(point.Span);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        if (!double.IsFinite(radius)
            || radius < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(radius));
        }

        return DeferredRadius(point.ToArray(), radius, options, cancellationToken);
    }

    /// <summary>Streams an inclusive Cartesian box in complete node order without an eager match list.</summary>
    /// <param name="lower">The finite inclusive lower bounds, captured before returning.</param>
    /// <param name="upper">The finite inclusive upper bounds, captured before returning.</param>
    /// <param name="options">The execution limits, measured from first enumeration demand.</param>
    /// <param name="cancellationToken">Cancels traversal and subsequent enumeration demands.</param>
    /// <returns>A deferred match sequence with absent distances.</returns>
    public IEnumerable<GraphKdMatch<TGraphKey, TNodeKey>> EnumerateRange(
        ReadOnlyMemory<double> lower,
        ReadOnlyMemory<double> upper,
        GraphQueryOptions options,
        CancellationToken cancellationToken
    )
    {
        ValidateDimensions(lower.Span);
        ValidateDimensions(upper.Span);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        // WHY: Coordinate pairs share the same ordinal; indexed validation avoids pair allocations.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var axis = 0; axis < Dimensions; axis++)
        {
            if (lower.Span[axis] > upper.Span[axis])
            {
                throw new ArgumentException("A spatial lower boundary exceeds its upper boundary.", nameof(lower));
            }
        }

        return DeferredRange(lower.ToArray(), upper.ToArray(), options, cancellationToken);
    }

    internal IEnumerable<GraphKdMatch<TGraphKey, TNodeKey>> EnumerateRadius(
        ReadOnlyMemory<double> point,
        double radius,
        GraphExecutionScope execution
    )
    {
        ValidateDimensions(point.Span);

        if (!double.IsFinite(radius)
            || radius < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(radius));
        }

        execution.Checkpoint();

        return EnumerateRadiusCore(point.ToArray(), radius, execution);
    }

    internal IEnumerable<GraphKdMatch<TGraphKey, TNodeKey>> EnumerateRange(
        ReadOnlyMemory<double> lower,
        ReadOnlyMemory<double> upper,
        GraphExecutionScope execution
    )
    {
        ValidateDimensions(lower.Span);
        ValidateDimensions(upper.Span);

        // WHY: The EF bridge shares one execution ledger instead of restarting budgets after source reads.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var axis = 0; axis < Dimensions; axis++)
        {
            if (lower.Span[axis] > upper.Span[axis])
            {
                throw new ArgumentException("A spatial lower boundary exceeds its upper boundary.", nameof(lower));
            }
        }

        execution.Checkpoint();

        return EnumerateRangeCore(lower.ToArray(), upper.ToArray(), execution);
    }

    private IEnumerable<GraphKdMatch<TGraphKey, TNodeKey>> DeferredRadius(
        double[] origin,
        double radius,
        GraphQueryOptions options,
        CancellationToken cancellationToken
    )
    {
        // WHY: The public stream starts its elapsed budget at first demand; an EF stream supplies its existing scope.
        var execution = new GraphExecutionScope(options, cancellationToken);

        foreach (var match in EnumerateRadiusCore(origin, radius, execution))
        {
            yield return match;
        }
    }

    private IEnumerable<GraphKdMatch<TGraphKey, TNodeKey>> DeferredRange(
        double[] lower,
        double[] upper,
        GraphQueryOptions options,
        CancellationToken cancellationToken
    )
    {
        var execution = new GraphExecutionScope(options, cancellationToken);

        foreach (var match in EnumerateRangeCore(lower, upper, execution))
        {
            yield return match;
        }
    }

    private IEnumerable<GraphKdMatch<TGraphKey, TNodeKey>> EnumerateRadiusCore(
        double[] origin,
        double radius,
        GraphExecutionScope execution
    )
    {
        var cancellationToken = execution.CancellationToken;
        execution.Checkpoint(cancellationToken);
        var frontier = new PriorityQueue<PendingNode, double>();
        var matches = new PriorityQueue<Candidate, Candidate>(
            Comparer<Candidate>.Create((left, right) =>
                CompareCandidate(origin, left, right)));

        execution.Retain(1, GraphRetainedRole.Scratch);
        long retained = 1;

        try
        {
            EnqueueRadiusNode(frontier, RootOrdinal, 0, execution, ref retained);

            while (frontier.Count > 0
                || matches.Count > 0)
            {
                execution.Checkpoint(cancellationToken);
                var hasCandidate = matches.TryPeek(out var candidate, out _);

                // WHY: A result can be emitted only after every remaining subtree lower bound exceeds it.
                // Overlapping rounded bounds force expansion, so uncertain arithmetic never hides a nearer point.
                if (hasCandidate
                    && (!frontier.TryPeek(out _, out var lowerBound) || lowerBound > candidate.Bounds.Upper))
                {
                    matches.Dequeue();
                    execution.Release(1, GraphRetainedRole.Scratch);
                    retained--;
                    var point = candidate.Point;

                    yield return new GraphKdMatch<TGraphKey, TNodeKey>(
                        _references[point],
                        _coordinates.AsMemory(point * Dimensions, Dimensions),
                        GraphKdDistance.Display(origin, PointCoordinates(point)));

                    execution.Checkpoint(cancellationToken);

                    continue;
                }

                var pending = frontier.Dequeue();
                execution.Release(1, GraphRetainedRole.Scratch);
                retained--;
                execution.AcquireTransition();
                var node = _nodes[pending.Ordinal];
                var bounds = GraphKdDistance.Measure(origin, PointCoordinates(node.Point));

                if (GraphKdDistance.WithinRadius(origin, PointCoordinates(node.Point), bounds, radius))
                {
                    execution.Retain(1, GraphRetainedRole.Scratch);
                    retained++;
                    var match = new Candidate(node.Point, bounds);
                    matches.Enqueue(match, match);
                }

                var split = _coordinates[node.Point * Dimensions + node.Axis];
                var below = origin[node.Axis] <= split;
                EnqueueRadiusNode(
                    frontier,
                    below
                        ? node.Left
                        : node.Right,
                    pending.LowerBound,
                    execution,
                    ref retained);

                if (GraphKdDistance.PlaneWithinRadius(origin[node.Axis], split, radius))
                {
                    var planeLowerBound = Math.Max(
                        pending.LowerBound,
                        GraphKdDistance.Axis(origin[node.Axis], split)
                            .Lower);

                    EnqueueRadiusNode(
                        frontier,
                        below
                            ? node.Right
                            : node.Left,
                        planeLowerBound,
                        execution,
                        ref retained);
                }
            }
        }
        finally
        {
            // WHY: Early disposal and failed searches release pending states without cancelling cleanup.
            execution.Release(retained, GraphRetainedRole.Scratch);
        }
    }

    private IEnumerable<GraphKdMatch<TGraphKey, TNodeKey>> EnumerateRangeCore(
        double[] lower,
        double[] upper,
        GraphExecutionScope execution
    )
    {
        var cancellationToken = execution.CancellationToken;
        execution.Checkpoint(cancellationToken);
        var frontier = new PriorityQueue<PendingRange, int>();
        execution.Retain(2, GraphRetainedRole.Scratch);
        long retained = 2;

        try
        {
            EnqueueRangeNode(frontier, RootOrdinal, execution, ref retained);

            while (frontier.TryDequeue(out var pending, out _))
            {
                execution.Release(1, GraphRetainedRole.Scratch);
                retained--;
                execution.AcquireTransition();
                var node = _nodes[pending.Ordinal];

                if (pending.Point)
                {
                    yield return new GraphKdMatch<TGraphKey, TNodeKey>(
                        _references[node.Point],
                        _coordinates.AsMemory(node.Point * Dimensions, Dimensions),
                        distance: null);

                    execution.Checkpoint(cancellationToken);

                    continue;
                }

                var point = PointCoordinates(node.Point);
                var included = true;

                // WHY: Each candidate is checked against every axis, preserving inclusive box semantics.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var axis = 0; axis < Dimensions; axis++)
                {
                    if (point[axis] < lower[axis]
                        || point[axis] > upper[axis])
                    {
                        included = false;
                        break;
                    }
                }

                if (included)
                {
                    execution.Retain(1, GraphRetainedRole.Scratch);
                    retained++;
                    frontier.Enqueue(new PendingRange(pending.Ordinal, point: true), _ranks[node.Point]);
                }

                if (lower[node.Axis] <= point[node.Axis])
                {
                    EnqueueRangeNode(frontier, node.Left, execution, ref retained);
                }

                if (upper[node.Axis] >= point[node.Axis])
                {
                    EnqueueRangeNode(frontier, node.Right, execution, ref retained);
                }
            }
        }
        finally
        {
            // WHY: Early disposal and failed searches release pending states without cancelling cleanup.
            execution.Release(retained, GraphRetainedRole.Scratch);
        }
    }

    private static void EnqueueRadiusNode(
        PriorityQueue<PendingNode, double> frontier,
        int? ordinal,
        double lowerBound,
        GraphExecutionScope execution,
        ref long retained
    )
    {
        if (ordinal is { } present)
        {
            execution.Retain(1, GraphRetainedRole.Scratch);
            retained++;
            frontier.Enqueue(new PendingNode(present, lowerBound), lowerBound);
        }
    }

    private void EnqueueRangeNode(
        PriorityQueue<PendingRange, int> frontier,
        int? ordinal,
        GraphExecutionScope execution,
        ref long retained
    )
    {
        if (ordinal is { } present)
        {
            execution.Retain(1, GraphRetainedRole.Scratch);
            retained++;
            frontier.Enqueue(new PendingRange(present, point: false), _nodes[present].MinimumRank);
        }
    }

    private int CompareCandidate(
        ReadOnlySpan<double> origin,
        Candidate left,
        Candidate right
    )
    {
        var comparison = GraphKdDistance.Compare(
            origin,
            PointCoordinates(left.Point),
            left.Bounds,
            PointCoordinates(right.Point),
            right.Bounds);

        return comparison is 0
            ? _nodeOrder.Compare(_references[left.Point], _references[right.Point])
            : comparison;
    }

    private ReadOnlySpan<double> PointCoordinates(
        int point
    ) => _coordinates.AsSpan(point * Dimensions, Dimensions);

    private readonly struct PendingNode
    {
        internal PendingNode(
            int ordinal,
            double lowerBound
        )
        {
            Ordinal = ordinal;
            LowerBound = lowerBound;
        }

        internal int Ordinal { get; }
        internal double LowerBound { get; }
    }

    private readonly struct PendingRange
    {
        internal PendingRange(
            int ordinal,
            bool point
        )
        {
            Ordinal = ordinal;
            Point = point;
        }

        internal int Ordinal { get; }
        internal bool Point { get; }
    }
}
