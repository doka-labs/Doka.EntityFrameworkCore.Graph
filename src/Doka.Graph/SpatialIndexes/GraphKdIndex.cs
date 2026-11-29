namespace Doka.Graph;

/// <summary>Provides exact Cartesian searches over an immutable, median-balanced k-d index.</summary>
/// <typeparam name="TGraphKey">The complete graph identity type.</typeparam>
/// <typeparam name="TNodeKey">The complete node identity type.</typeparam>
/// <remarks>Refresh and synchronous publication belong to the owning snapshot lifecycle, not this algorithm.</remarks>
[PublicAPI]
public sealed partial class GraphKdIndex<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    private readonly double[] _coordinates;
    private readonly IComparer<NodeReference<TGraphKey, TNodeKey>> _nodeOrder;
    private readonly TreeNode[] _nodes;
    private readonly int[] _ranks;
    private readonly NodeReference<TGraphKey, TNodeKey>[] _references;

    /// <summary>Captures points and constructs a balanced tree without retaining the caller's collection.</summary>
    /// <param name="dimensions">The positive fixed dimension count.</param>
    /// <param name="points">Points with distinct complete node identities.</param>
    /// <param name="nodeOrder">The qualified unique reference order used to resolve equal distances.</param>
    /// <param name="equality">The qualified complete reference equality.</param>
    /// <param name="cancellationToken">Cancels validation, capture, and construction.</param>
    public GraphKdIndex(
        int dimensions,
        IReadOnlyList<GraphKdPoint<TGraphKey, TNodeKey>> points,
        IComparer<NodeReference<TGraphKey, TNodeKey>> nodeOrder,
        IEqualityComparer<NodeReference<TGraphKey, TNodeKey>> equality,
        CancellationToken cancellationToken
    ) : this(dimensions, points, nodeOrder, equality, GraphQueryOptions.Resolve(), cancellationToken) { }

    /// <summary>Captures and constructs a balanced tree under explicit execution limits.</summary>
    /// <param name="dimensions">The positive fixed dimension count.</param>
    /// <param name="points">Points with distinct complete node identities.</param>
    /// <param name="nodeOrder">The qualified unique reference order.</param>
    /// <param name="equality">The qualified complete reference equality.</param>
    /// <param name="options">The construction resource limits.</param>
    /// <param name="cancellationToken">Cancels validation, capture, and construction.</param>
    public GraphKdIndex(
        int dimensions,
        IReadOnlyList<GraphKdPoint<TGraphKey, TNodeKey>> points,
        IComparer<NodeReference<TGraphKey, TNodeKey>> nodeOrder,
        IEqualityComparer<NodeReference<TGraphKey, TNodeKey>> equality,
        GraphQueryOptions options,
        CancellationToken cancellationToken
    ) : this(dimensions, points, nodeOrder, equality, new GraphExecutionScope(options, cancellationToken)) { }

    internal GraphKdIndex(
        int dimensions,
        IReadOnlyList<GraphKdPoint<TGraphKey, TNodeKey>> points,
        IComparer<NodeReference<TGraphKey, TNodeKey>> nodeOrder,
        IEqualityComparer<NodeReference<TGraphKey, TNodeKey>> equality,
        GraphExecutionScope execution
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dimensions);
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(nodeOrder);
        ArgumentNullException.ThrowIfNull(equality);
        var cancellationToken = execution.CancellationToken;
        execution.Checkpoint(cancellationToken);
        execution.Retain(checked((long)points.Count * 5), GraphRetainedRole.Scratch);
        try
        {
            Dimensions = dimensions;
            _nodeOrder = nodeOrder;
            _references = new NodeReference<TGraphKey, TNodeKey>[points.Count];
            _coordinates = new double[checked(points.Count * dimensions)];
            _nodes = new TreeNode[points.Count];
            _ranks = new int[points.Count];
            var permutation = new int[points.Count];
            var identities = new HashSet<NodeReference<TGraphKey, TNodeKey>>(points.Count, equality);

            // WHY: Ordered input capture copies each coordinate segment into one flat, owned allocation.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < points.Count; index++)
            {
                execution.AcquireTransition();
                var point = points[index] ?? throw new ArgumentException("A spatial point is null.", nameof(points));
                point.Node.EnsureValid();
                ValidateDimensions(point.Coordinates.Span);

                if (!identities.Add(point.Node))
                {
                    throw new ArgumentException(
                        "A graph node occurs more than once in the spatial index.",
                        nameof(points));
                }

                _references[index] = point.Node;
                point.Coordinates.Span.CopyTo(_coordinates.AsSpan(index * dimensions, dimensions));
                permutation[index] = index;
            }

            SortReferences(permutation, execution);

            // WHY: Distinct identities must also be distinguishable by the caller's complete tie order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 1; index < permutation.Length; index++)
            {
                execution.Checkpoint(cancellationToken);

                if (nodeOrder.Compare(_references[permutation[index - 1]], _references[permutation[index]]) is 0)
                {
                    throw new ArgumentException("The spatial node order is not unique.", nameof(nodeOrder));
                }
            }

            // WHY: Subtree minimum ranks allow globally node-ordered box streaming without collecting every match.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < permutation.Length; index++)
            {
                execution.Checkpoint(cancellationToken);
                _ranks[permutation[index]] = index;
            }

            RootOrdinal = Build(permutation, 0, permutation.Length, 0, execution);
        }
        finally
        {
            // WHY: Construction transfers its captured snapshot to the caller and releases its working ledger.
            execution.Release(checked((long)points.Count * 5), GraphRetainedRole.Scratch);
        }
    }

    /// <summary>Gets the fixed positive number of Cartesian dimensions.</summary>
    public int Dimensions { get; }

    /// <summary>Gets the number of captured graph nodes.</summary>
    public int Count => _nodes.Length;

    /// <summary>Gets the snapshot root ordinal, or null for an empty index.</summary>
    public int? RootOrdinal { get; }

    /// <summary>Produces read-only snapshot node descriptions only when explicitly requested.</summary>
    /// <param name="cancellationToken">Cancels inspection materialization.</param>
    /// <returns>Descriptions indexed by their snapshot-local ordinal.</returns>
    public IReadOnlyList<GraphKdNode<TGraphKey, TNodeKey>> Inspect(
        CancellationToken cancellationToken
    ) => Inspect(GraphQueryOptions.Resolve(), cancellationToken);

    /// <summary>Produces snapshot node descriptions under explicit execution limits.</summary>
    /// <param name="options">The inspection resource limits.</param>
    /// <param name="cancellationToken">Cancels inspection materialization.</param>
    /// <returns>Descriptions indexed by their snapshot-local ordinal.</returns>
    public IReadOnlyList<GraphKdNode<TGraphKey, TNodeKey>> Inspect(
        GraphQueryOptions options,
        CancellationToken cancellationToken
    ) => Inspect(new GraphExecutionScope(options, cancellationToken));

    internal IReadOnlyList<GraphKdNode<TGraphKey, TNodeKey>> Inspect(
        GraphExecutionScope execution
    )
    {
        execution.Checkpoint();
        execution.Retain(Count, GraphRetainedRole.Scratch);

        try
        {
            var result = new GraphKdNode<TGraphKey, TNodeKey>[Count];

            // WHY: Inspection preserves the tree's exact ordinals without producing a separate object graph.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < result.Length; index++)
            {
                result[index] = InspectNode(index, execution);
            }

            return Array.AsReadOnly(result);
        }
        finally
        {
            execution.Release(Count, GraphRetainedRole.Scratch);
        }
    }

    /// <summary>Describes one exact snapshot ordinal without allocating a full inspection collection.</summary>
    internal GraphKdNode<TGraphKey, TNodeKey> InspectNode(
        int ordinal,
        GraphExecutionScope execution
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ordinal);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(ordinal, Count);
        execution.AcquireTransition();
        var node = _nodes[ordinal];

        // WHY: The immutable owned coordinate segment can be borrowed by the streamed value description;
        // copying it or materializing every tree node would make single-node inspection scale with tree size.
        return new GraphKdNode<TGraphKey, TNodeKey>(
            ordinal,
            node.Left,
            node.Right,
            node.Axis,
            _references[node.Point],
            _coordinates.AsMemory(node.Point * Dimensions, Dimensions));
    }

    private int? Build(
        int[] permutation,
        int start,
        int count,
        int axis,
        GraphExecutionScope execution
    )
    {
        if (count is 0)
        {
            return null;
        }

        execution.Checkpoint();
        var median = start + count / 2;
        Select(permutation, start, start + count - 1, median, axis, execution);
        var nextAxis = axis + 1 == Dimensions
            ? 0
            : axis + 1;

        var left = Build(permutation, start, median - start, nextAxis, execution);
        var right = Build(permutation, median + 1, start + count - median - 1, nextAxis, execution);
        var minimumRank = _ranks[permutation[median]];

        if (left is { } leftOrdinal)
        {
            minimumRank = Math.Min(minimumRank, _nodes[leftOrdinal].MinimumRank);
        }

        if (right is { } rightOrdinal)
        {
            minimumRank = Math.Min(minimumRank, _nodes[rightOrdinal].MinimumRank);
        }

        _nodes[median] = new TreeNode(permutation[median], axis, left, right, minimumRank);

        return median;
    }

    private void Select(
        int[] permutation,
        int left,
        int right,
        int desired,
        int axis,
        GraphExecutionScope execution
    )
    {
        var allowance = 2 * (32 - BitOperations.LeadingZeroCount((uint)(right - left + 1)));

        // WHY: In-place median selection avoids sorting every subtree and keeps build storage linear.
        while (left < right)
        {
            execution.Checkpoint();

            if (allowance-- is 0)
            {
                // WHY: Adversarial pivot sequences fall back to bounded in-place sorting instead of quadratic work.
                GraphKdSort.Sort(
                    permutation.AsSpan(left, right - left + 1),
                    (first, second) => ComparePoint(first, second, axis),
                    execution);

                return;
            }

            var pivot = permutation[left + (right - left) / 2];
            var lower = left;
            var upper = right;

            while (lower <= upper)
            {
                execution.AcquireTransition();
                while (ComparePoint(permutation[lower], pivot, axis) < 0)
                {
                    execution.AcquireTransition();
                    lower++;
                }

                while (ComparePoint(permutation[upper], pivot, axis) > 0)
                {
                    execution.AcquireTransition();
                    upper--;
                }

                if (lower <= upper)
                {
                    (permutation[lower], permutation[upper]) = (permutation[upper], permutation[lower]);
                    lower++;
                    upper--;
                }
            }

            if (desired <= upper)
            {
                right = upper;
            }
            else if (desired >= lower)
            {
                left = lower;
            }
            else
            {
                return;
            }
        }
    }

    private int ComparePoint(
        int left,
        int right,
        int axis
    )
    {
        var comparison = _coordinates[left * Dimensions + axis]
            .CompareTo(_coordinates[right * Dimensions + axis]);

        return comparison is 0
            ? _nodeOrder.Compare(_references[left], _references[right])
            : comparison;
    }

    private void SortReferences(
        int[] permutation,
        GraphExecutionScope execution
    ) => GraphKdSort.Sort(
        permutation,
        (left, right) => _nodeOrder.Compare(_references[left], _references[right]),
        execution);

    private void ValidateDimensions(
        ReadOnlySpan<double> coordinates
    )
    {
        if (coordinates.Length != Dimensions)
        {
            throw new ArgumentException(
                "The coordinate count differs from the spatial index dimensions.",
                nameof(coordinates));
        }

        GraphKdDistance.Validate(coordinates);
    }

    private readonly struct TreeNode
    {
        internal TreeNode(
            int point,
            int axis,
            int? left,
            int? right,
            int minimumRank
        )
        {
            Point = point;
            Axis = axis;
            Left = left;
            Right = right;
            MinimumRank = minimumRank;
        }

        internal int Point { get; }
        internal int Axis { get; }
        internal int? Left { get; }
        internal int? Right { get; }
        internal int MinimumRank { get; }
    }
}
