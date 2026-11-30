namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reads one explicitly retained spatial generation without changing business graph relationships.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <remarks>Coordinates and references are captured index data, not historical Host entities.</remarks>
[PublicAPI]
public sealed class GraphKdIndexSnapshot<TGraphKey, TNodeKey> : IDisposable, IGraphNodeIndexProcessGeneration
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    private readonly GraphNodeIndexBinding<TGraphKey, TNodeKey> _binding;
    private readonly GraphNodeIndexSnapshotLifetime _lifetime;
    private readonly IComparer<NodeReference<TGraphKey, TNodeKey>> _nodeOrder;
    private readonly IDisposable? _pin;

    private readonly string _positionIdentity;
    private readonly GraphNodeIndexStoredGeneration? _stored;
    private bool _disposed;
    private GraphKdIndex<TGraphKey, TNodeKey>? _process;

    internal GraphKdIndexSnapshot(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        Guid generation,
        GraphKdIndex<TGraphKey, TNodeKey> process,
        IComparer<NodeReference<TGraphKey, TNodeKey>> nodeOrder,
        GraphNodeIndexSnapshotLifetime? lifetime = null
    )
    {
        _binding = binding;
        _process = process;
        _nodeOrder = nodeOrder;
        _lifetime = lifetime ?? new GraphNodeIndexSnapshotLifetime();
        Generation = generation;
        Count = process.Count;
        _positionIdentity = binding.PositionBinding(generation);
    }

    internal GraphKdIndexSnapshot(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        GraphNodeIndexStoredGeneration stored,
        IComparer<NodeReference<TGraphKey, TNodeKey>> nodeOrder,
        GraphNodeIndexSnapshotLifetime? lifetime = null
    )
    {
        _binding = binding;
        _stored = stored;
        _nodeOrder = nodeOrder;
        _lifetime = lifetime ?? new GraphNodeIndexSnapshotLifetime();
        Generation = stored.Generation;
        Count = stored.Count;
        _positionIdentity = binding.PositionBinding(stored.Generation);
        _pin = GraphNodeIndexReaderPins<TGraphKey, TNodeKey>.Retain(binding, stored.Generation);
    }

    /// <summary>Gets the identity of this captured generation.</summary>
    public Guid Generation { get; }

    /// <summary>Gets the captured population size.</summary>
    public long Count { get; }

    /// <summary>
    /// Releases this reader's process generation and prevents subsequent queries through this reader.
    /// </summary>
    /// <remarks>Database retirement is a separate explicit lifecycle operation.</remarks>
    public void Dispose()
    {
        _disposed = true;
        _process = null;
        _pin?.Dispose();
    }

    void IGraphNodeIndexProcessGeneration.Invalidate() => Invalidate();

    internal GraphKdIndexSnapshot<TGraphKey, TNodeKey> Rebind(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding
    ) => _process is { } process
        ? new GraphKdIndexSnapshot<TGraphKey, TNodeKey>(binding, Generation, process, _nodeOrder, _lifetime)
        : new GraphKdIndexSnapshot<TGraphKey, TNodeKey>(
            binding,
            _stored ?? throw new InvalidOperationException("The snapshot has no generation."),
            _nodeOrder,
            _lifetime);

    internal void Invalidate() => _lifetime.Invalidate();

    /// <summary>
    /// Describes at most the requested nearest points, ordered by exact distance and complete node order.
    /// </summary>
    /// <param name="point">The finite Cartesian coordinates, copied when this request is described.</param>
    /// <param name="count">The nonnegative maximum number of matches.</param>
    /// <returns>A deferred query against this generation.</returns>
    public GraphNodeIndexQuery<GraphKdMatch<TGraphKey, TNodeKey>> Nearest(
        ReadOnlyMemory<double> point,
        int count
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var captured = Capture(point);

        return Query(
            $"nearest:{count}:{CoordinateBinding(captured)}",
            (execution, cancellationToken) => _process is { } process
                ? new GraphNodeIndexStreams<GraphKdMatch<TGraphKey, TNodeKey>>(
                    process.Nearest(captured, count, execution))
                : ReadNearestAsync(captured, count, execution, cancellationToken),
            (session, execution, cancellationToken) => _process is { } process
                ? new GraphNodeIndexStreams<GraphKdMatch<TGraphKey, TNodeKey>>(
                    process.Nearest(captured, count, execution))
                : ReadNearestInSessionAsync(session, captured, count, execution, cancellationToken));
    }

    /// <summary>Describes points within an inclusive radius in exact distance order.</summary>
    /// <param name="point">The finite Cartesian center, copied when this request is described.</param>
    /// <param name="radius">The finite nonnegative radius.</param>
    /// <returns>A deferred, streaming query against this generation.</returns>
    public GraphNodeIndexQuery<GraphKdMatch<TGraphKey, TNodeKey>> WithinRadius(
        ReadOnlyMemory<double> point,
        double radius
    )
    {
        if (!double.IsFinite(radius)
            || radius < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(radius));
        }

        var captured = Capture(point);

        return Query(
            $"radius:{radius.ToString("R", CultureInfo.InvariantCulture)}:{CoordinateBinding(captured)}",
            (execution, cancellationToken) => _process is { } process
                ? new GraphNodeIndexStreams<GraphKdMatch<TGraphKey, TNodeKey>>(
                    process.EnumerateRadius(captured, radius, execution))
                : ReadRadiusAsync(captured, radius, execution, cancellationToken),
            (session, execution, cancellationToken) => _process is { } process
                ? new GraphNodeIndexStreams<GraphKdMatch<TGraphKey, TNodeKey>>(
                    process.EnumerateRadius(captured, radius, execution))
                : Search(session)
                    .RadiusAsync(captured, radius, cancellationToken));
    }

    /// <summary>Describes points inside an inclusive axis-aligned box in complete node order.</summary>
    /// <param name="lower">The finite lower bounds.</param>
    /// <param name="upper">The finite upper bounds, not below the matching lower bounds.</param>
    /// <returns>A deferred, streaming query with no invented distance for box matches.</returns>
    public GraphNodeIndexQuery<GraphKdMatch<TGraphKey, TNodeKey>> WithinRange(
        ReadOnlyMemory<double> lower,
        ReadOnlyMemory<double> upper
    )
    {
        var capturedLower = Capture(lower);
        var capturedUpper = Capture(upper);

        // WHY: Compare paired axes directly without a LINQ predicate or secondary enumerator.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var axis = 0; axis < capturedLower.Length; axis++)
        {
            if (capturedLower[axis] > capturedUpper[axis])
            {
                throw new ArgumentException("A box lower bound exceeds its upper bound.", nameof(upper));
            }
        }

        return Query(
            $"box:{CoordinateBinding(capturedLower)}:{CoordinateBinding(capturedUpper)}",
            (execution, cancellationToken) => _process is { } process
                ? new GraphNodeIndexStreams<GraphKdMatch<TGraphKey, TNodeKey>>(
                    process.EnumerateRange(capturedLower, capturedUpper, execution))
                : ReadRangeAsync(capturedLower, capturedUpper, execution, cancellationToken),
            (session, execution, cancellationToken) => _process is { } process
                ? new GraphNodeIndexStreams<GraphKdMatch<TGraphKey, TNodeKey>>(
                    process.EnumerateRange(capturedLower, capturedUpper, execution))
                : Search(session)
                    .RangeAsync(capturedLower, capturedUpper, cancellationToken));
    }

    /// <summary>Describes the captured k-d topology without making its partitions independent business nodes.</summary>
    /// <returns>A read-only stream bound to this exact generation.</returns>
    public GraphNodeIndexQuery<GraphKdNode<TGraphKey, TNodeKey>> Inspect()
    {
        Validate();

        return new GraphNodeIndexQuery<GraphKdNode<TGraphKey, TNodeKey>>(
            $"{_positionIdentity}:inspect",
            _binding.Execution.Options,
            Validate,
            (execution, cancellationToken) => _process is { } process
                ? new GraphNodeIndexStreams<GraphKdNode<TGraphKey, TNodeKey>>(InspectProcess(process, execution))
                : InspectStoredAsync(execution, cancellationToken));
    }

    private static IEnumerable<GraphKdNode<TGraphKey, TNodeKey>> InspectProcess(
        GraphKdIndex<TGraphKey, TNodeKey> process,
        GraphExecutionScope execution
    )
    {
        // WHY: Explicit inspection borrows immutable point segments and emits one node without a duplicate tree array.
        for (var ordinal = 0; ordinal < process.Count; ordinal++)
        {
            yield return process.InspectNode(ordinal, execution);
        }
    }

    private IAsyncEnumerable<GraphKdNode<TGraphKey, TNodeKey>> InspectStoredAsync(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => GraphNodeIndexReadOperation.ReadAsync(
        _binding.Host,
        _binding.Platform,
        execution,
        InspectInSessionAsync,
        cancellationToken);

    private async IAsyncEnumerable<GraphKdNode<TGraphKey, TNodeKey>> InspectInSessionAsync(
        GraphRelationalReadSession session,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        // WHY: Factory and demand share the operation token; explicit demand cancellation needs no linked source.
        // ReSharper disable once RedundantWithCancellation
        await foreach (var node in Search(session)
            .InspectAsync(cancellationToken)
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            yield return new GraphKdNode<TGraphKey, TNodeKey>(
                checked((int)node.Ordinal),
                node.Left is { } left
                    ? checked((int)left)
                    : null,
                node.Right is { } right
                    ? checked((int)right)
                    : null,
                node.SplitAxis,
                new NodeReference<TGraphKey, TNodeKey>(_binding.Graph, node.Key),
                node.Coordinates);
        }
    }

    private GraphNodeIndexQuery<GraphKdMatch<TGraphKey, TNodeKey>> Query(
        string operation,
        Func<GraphExecutionScope, CancellationToken, IAsyncEnumerable<GraphKdMatch<TGraphKey, TNodeKey>>> open,
        Func<GraphRelationalReadSession, GraphExecutionScope, CancellationToken,
            IAsyncEnumerable<GraphKdMatch<TGraphKey, TNodeKey>>> readInSession
    )
    {
        Validate();

        // WHY: The semantic generation binding permits independent compatible calls and rejects other populations.
        return new GraphNodeIndexQuery<GraphKdMatch<TGraphKey, TNodeKey>>(
            $"{_positionIdentity}:{operation}",
            _binding.Execution.Options,
            Validate,
            open,
            new GraphNodeIndexProjectionBinding<GraphKdMatch<TGraphKey, TNodeKey>>(
                _binding.Host,
                _binding.GraphInstance,
                _binding.Descriptor,
                _binding.Platform,
                static (match, key) => GraphRelationalProjection.Split(key, match.Node.Key),
                readInSession));
    }

    private double[] Capture(
        ReadOnlyMemory<double> coordinates
    )
    {
        Validate();

        if (coordinates.Length != _binding.Descriptor.Dimensions)
        {
            throw new ArgumentException(
                "Coordinates must match the declared index dimension count.",
                nameof(coordinates));
        }

        var captured = coordinates.ToArray();

        foreach (var coordinate in captured.AsSpan())
        {
            if (!double.IsFinite(coordinate))
            {
                throw new ArgumentException("Coordinates must be finite.", nameof(coordinates));
            }
        }

        return captured;
    }

    private static string CoordinateBinding(
        double[] coordinates
    ) => string.Join(",", coordinates.Select(static value => value.ToString("R", CultureInfo.InvariantCulture)));

    private IAsyncEnumerable<GraphKdMatch<TGraphKey, TNodeKey>> ReadNearestAsync(
        double[] point,
        int count,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => GraphNodeIndexReadOperation.ReadAsync(
        _binding.Host,
        _binding.Platform,
        execution,
        (session, operationCancellationToken) => ReadNearestInSessionAsync(
            session,
            point,
            count,
            execution,
            operationCancellationToken),
        cancellationToken);

    private async IAsyncEnumerable<GraphKdMatch<TGraphKey, TNodeKey>> ReadNearestInSessionAsync(
        GraphRelationalReadSession session,
        double[] point,
        int count,
        GraphExecutionScope execution,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var search = Search(session);
        var matches = await search
            .NearestAsync(point, count, cancellationToken)
            .ConfigureAwait(false);

        // WHY: The native search already returns a bounded distance-ordered candidate set.
        foreach (var match in matches)
        {
            session.Validate(execution, cancellationToken);
            yield return match;
        }
    }

    private IAsyncEnumerable<GraphKdMatch<TGraphKey, TNodeKey>> ReadRadiusAsync(
        double[] point,
        double radius,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => GraphNodeIndexReadOperation.ReadAsync(
        _binding.Host,
        _binding.Platform,
        execution,
        (session, operationCancellationToken) => Search(session)
            .RadiusAsync(
                point,
                radius,
                operationCancellationToken),
        cancellationToken);

    private IAsyncEnumerable<GraphKdMatch<TGraphKey, TNodeKey>> ReadRangeAsync(
        double[] lower,
        double[] upper,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => GraphNodeIndexReadOperation.ReadAsync(
        _binding.Host,
        _binding.Platform,
        execution,
        (session, operationCancellationToken) => Search(session)
            .RangeAsync(
                lower,
                upper,
                operationCancellationToken),
        cancellationToken);

    private GraphNodeIndexKdSearch<TGraphKey, TNodeKey> Search(
        GraphRelationalReadSession session
    ) => new(
        new GraphNodeIndexGenerationStore<TNodeKey>(
            _binding.Host,
            _binding.Descriptor,
            _binding.GraphInstance,
            session),
        _stored ?? throw new InvalidOperationException("The snapshot has no stored generation."),
        _binding.Graph,
        _binding.Descriptor.Dimensions,
        _nodeOrder,
        session.Execution);

    private void Validate()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _lifetime.Validate();
        _binding.Validate();
    }
}
