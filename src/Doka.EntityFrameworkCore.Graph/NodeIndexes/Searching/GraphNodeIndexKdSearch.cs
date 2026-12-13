namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Searches captured persistent tree nodes without rebuilding a process index.</summary>
internal sealed partial class GraphNodeIndexKdSearch<TGraphKey, TNodeKey>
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
        List<GraphKdMatch<TGraphKey, TNodeKey>> result = [];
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
            await foreach (var match in Search(origin, null, count == 1, cancellationToken)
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

        return Search(Capture(point), radius, false, cancellationToken);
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
}
