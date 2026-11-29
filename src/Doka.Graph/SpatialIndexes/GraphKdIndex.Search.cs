namespace Doka.Graph;

public sealed partial class GraphKdIndex<TGraphKey, TNodeKey>
{
    /// <summary>Finds the nearest point, resolving equal distances by the qualified node order.</summary>
    /// <param name="point">The finite query coordinates.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    /// <returns>The nearest match, or null for an empty index.</returns>
    public GraphKdMatch<TGraphKey, TNodeKey>? Nearest(
        ReadOnlySpan<double> point,
        CancellationToken cancellationToken
    ) => Nearest(point, GraphQueryOptions.Resolve(), cancellationToken);

    /// <summary>Finds the nearest point under explicit execution limits.</summary>
    /// <param name="point">The finite query coordinates.</param>
    /// <param name="options">The search resource limits.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    /// <returns>The nearest match, or null for an empty index.</returns>
    public GraphKdMatch<TGraphKey, TNodeKey>? Nearest(
        ReadOnlySpan<double> point,
        GraphQueryOptions options,
        CancellationToken cancellationToken
    ) => Nearest(point, new GraphExecutionScope(options, cancellationToken));

    internal GraphKdMatch<TGraphKey, TNodeKey>? Nearest(
        ReadOnlySpan<double> point,
        GraphExecutionScope execution
    )
    {
        ValidateDimensions(point);
        execution.Checkpoint();

        if (RootOrdinal is null)
        {
            return null;
        }

        execution.Retain(1, GraphRetainedRole.Scratch);

        try
        {
            Candidate candidate = default;
            var found = false;
            VisitSingle(point, RootOrdinal, ref candidate, ref found, execution);

            return new GraphKdMatch<TGraphKey, TNodeKey>(
                _references[candidate.Point],
                _coordinates.AsMemory(candidate.Point * Dimensions, Dimensions),
                GraphKdDistance.Display(point, PointCoordinates(candidate.Point)));
        }
        finally
        {
            execution.Release(1, GraphRetainedRole.Scratch);
        }
    }

    /// <summary>Finds at most the requested number of nearest points in deterministic distance order.</summary>
    /// <param name="point">The finite query coordinates.</param>
    /// <param name="count">The nonnegative maximum result count.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    /// <returns>Matches ordered by exact distance and then unique node order.</returns>
    public IReadOnlyList<GraphKdMatch<TGraphKey, TNodeKey>> Nearest(
        ReadOnlySpan<double> point,
        int count,
        CancellationToken cancellationToken
    ) => Nearest(point, count, GraphQueryOptions.Resolve(), cancellationToken);

    /// <summary>Finds nearest points under explicit execution limits.</summary>
    /// <param name="point">The finite query coordinates.</param>
    /// <param name="count">The nonnegative maximum result count.</param>
    /// <param name="options">The search resource limits.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    /// <returns>Matches ordered by exact distance and then unique node order.</returns>
    public IReadOnlyList<GraphKdMatch<TGraphKey, TNodeKey>> Nearest(
        ReadOnlySpan<double> point,
        int count,
        GraphQueryOptions options,
        CancellationToken cancellationToken
    ) => Nearest(point, count, new GraphExecutionScope(options, cancellationToken));

    internal IReadOnlyList<GraphKdMatch<TGraphKey, TNodeKey>> Nearest(
        ReadOnlySpan<double> point,
        int count,
        GraphExecutionScope execution
    )
    {
        ValidateDimensions(point);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        execution.Checkpoint();
        var capacity = Math.Min(count, Count);

        if (capacity is 0)
        {
            return Array.Empty<GraphKdMatch<TGraphKey, TNodeKey>>();
        }

        var retained = checked((long)capacity + 1);
        execution.Retain(retained, GraphRetainedRole.Scratch);

        try
        {
            var search = new Search(this, [.. point], execution, capacity);
            search.VisitNearest(RootOrdinal);

            return search.Complete(orderByDistance: true);
        }
        finally
        {
            execution.Release(retained, GraphRetainedRole.Scratch);
        }
    }

    /// <summary>Finds all points within an inclusive finite nonnegative radius.</summary>
    /// <param name="point">The finite query coordinates.</param>
    /// <param name="radius">The inclusive finite nonnegative radius.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    /// <returns>Matches ordered by distance and node order.</returns>
    public IReadOnlyList<GraphKdMatch<TGraphKey, TNodeKey>> WithinRadius(
        ReadOnlySpan<double> point,
        double radius,
        CancellationToken cancellationToken
    ) => WithinRadius(point, radius, GraphQueryOptions.Resolve(), cancellationToken);

    /// <summary>Finds radius matches under explicit execution limits.</summary>
    /// <param name="point">The finite query coordinates.</param>
    /// <param name="radius">The inclusive finite nonnegative radius.</param>
    /// <param name="options">The search resource limits.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    /// <returns>Matches ordered by distance and node order.</returns>
    public IReadOnlyList<GraphKdMatch<TGraphKey, TNodeKey>> WithinRadius(
        ReadOnlySpan<double> point,
        double radius,
        GraphQueryOptions options,
        CancellationToken cancellationToken
    ) => WithinRadius(point, radius, new GraphExecutionScope(options, cancellationToken));

    internal IReadOnlyList<GraphKdMatch<TGraphKey, TNodeKey>> WithinRadius(
        ReadOnlySpan<double> point,
        double radius,
        GraphExecutionScope execution
    )
    {
        ValidateDimensions(point);

        if (!double.IsFinite(radius)
            || radius < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(radius), "A radius must be finite and nonnegative.");
        }

        execution.Checkpoint();
        execution.Retain(1, GraphRetainedRole.Scratch);
        var search = new Search(this, [.. point], execution, capacity: null);

        try
        {
            search.VisitRadius(RootOrdinal, radius);

            return search.Complete(orderByDistance: true);
        }
        finally
        {
            search.ReleaseCandidates();
            execution.Release(1, GraphRetainedRole.Scratch);
        }
    }

    /// <summary>Finds points in an inclusive Cartesian box, ordered by complete node identity.</summary>
    /// <param name="lower">The finite inclusive lower boundary per axis.</param>
    /// <param name="upper">The finite inclusive upper boundary per axis.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    /// <returns>Matching points; distances are absent because a box has no query origin.</returns>
    public IReadOnlyList<GraphKdMatch<TGraphKey, TNodeKey>> WithinRange(
        ReadOnlySpan<double> lower,
        ReadOnlySpan<double> upper,
        CancellationToken cancellationToken
    ) => WithinRange(lower, upper, GraphQueryOptions.Resolve(), cancellationToken);

    /// <summary>Finds points in an inclusive Cartesian box under explicit execution limits.</summary>
    /// <param name="lower">The finite inclusive lower boundary per axis.</param>
    /// <param name="upper">The finite inclusive upper boundary per axis.</param>
    /// <param name="options">The search resource limits.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    /// <returns>Matching points in unique node order with absent distances.</returns>
    public IReadOnlyList<GraphKdMatch<TGraphKey, TNodeKey>> WithinRange(
        ReadOnlySpan<double> lower,
        ReadOnlySpan<double> upper,
        GraphQueryOptions options,
        CancellationToken cancellationToken
    ) => WithinRange(lower, upper, new GraphExecutionScope(options, cancellationToken));

    internal IReadOnlyList<GraphKdMatch<TGraphKey, TNodeKey>> WithinRange(
        ReadOnlySpan<double> lower,
        ReadOnlySpan<double> upper,
        GraphExecutionScope execution
    )
    {
        ValidateDimensions(lower);
        ValidateDimensions(upper);
        execution.Checkpoint();

        // WHY: Validate paired bounds by ordinal without materializing coordinate pairs.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var axis = 0; axis < Dimensions; axis++)
        {
            if (lower[axis] > upper[axis])
            {
                throw new ArgumentException("A spatial lower boundary exceeds its upper boundary.", nameof(lower));
            }
        }

        execution.Retain(2, GraphRetainedRole.Scratch);
        var search = new Search(this, [.. lower], execution, capacity: null);

        try
        {
            search.VisitRange(RootOrdinal, [.. upper]);

            return search.Complete(orderByDistance: false);
        }
        finally
        {
            search.ReleaseCandidates();
            execution.Release(2, GraphRetainedRole.Scratch);
        }
    }

    private void VisitSingle(
        ReadOnlySpan<double> origin,
        int? ordinal,
        ref Candidate candidate,
        ref bool found,
        GraphExecutionScope execution
    )
    {
        if (ordinal is not { } present)
        {
            return;
        }

        // WHY: A single-neighbor query keeps its best candidate on the stack and allocates no heap or query copy.
        execution.Retain(1, GraphRetainedRole.Scratch);

        try
        {
            execution.AcquireTransition();
            var node = _nodes[present];
            var bounds = GraphKdDistance.Measure(origin, PointCoordinates(node.Point));
            var examined = new Candidate(node.Point, bounds);

            if (!found
                || CompareCandidate(origin, examined, candidate) < 0)
            {
                candidate = examined;
                found = true;
            }

            if (IsGlobalZeroMinimum(origin, candidate))
            {
                return;
            }

            var split = _coordinates[node.Point * Dimensions + node.Axis];
            var below = origin[node.Axis] <= split;
            VisitSingle(
                origin,
                below
                    ? node.Left
                    : node.Right,
                ref candidate,
                ref found,
                execution);

            if (IsGlobalZeroMinimum(origin, candidate))
            {
                return;
            }

            if (GraphKdDistance.PlaneWithinPoint(
                origin,
                node.Axis,
                split,
                PointCoordinates(candidate.Point),
                candidate.Bounds))
            {
                VisitSingle(
                    origin,
                    below
                        ? node.Right
                        : node.Left,
                    ref candidate,
                    ref found,
                    execution);
            }
        }
        finally
        {
            execution.Release(1, GraphRetainedRole.Scratch);
        }
    }

    // WHY: Zero distance and the globally first reference prove the full optimum, including coincident-point ties.
    private bool IsGlobalZeroMinimum(
        ReadOnlySpan<double> origin,
        Candidate candidate
    ) => _ranks[candidate.Point] is 0 && origin.SequenceEqual(PointCoordinates(candidate.Point));
}
