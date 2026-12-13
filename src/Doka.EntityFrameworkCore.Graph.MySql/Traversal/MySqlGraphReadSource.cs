namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Adapts one structural request to bounded native reads under the core operation's existing scope.</summary>
internal sealed partial class MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>
    : IGraphFeatureStructuralReadSource<TGraphKey, TNodeKey, TEdgeKey>, IGraphEdgePrefetchSource<TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> _request;
    private MySqlGraphAdjacencyRead? _adjacency;
    private bool _adjacencyEligibilityKnown;
    private bool _adjacencyEligible;
    private bool _borrowed;
    private bool _disposed;
    private GraphPathWindow<TNodeKey, TEdgeKey, byte>? _paths;
    private bool _pathsChecked;
    private MySqlGraphSession? _session;
    private MySqlGraphTemporalAdmission<TGraphKey, TNodeKey, TEdgeKey>? _temporal;

    internal MySqlGraphReadSource(
        GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
    {
        ValidateShape(request);
        _request = request;
        Identity = new MySqlGraphIdentityResolution<TGraphKey, TNodeKey, TEdgeKey>(request);
        var nodes = request.Binding.Descriptor.Sources
            .First(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode);

        NodeComparer = MySqlGraphCanonicalComparer<TNodeKey>.Get(nodes.Key!);
        EdgeSources = Array.AsReadOnly(
            request
                .Binding
                .Descriptor
                .Sources
                .Where(source => source.Kind is GraphSourceKind.Edge)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());

        var edge = EdgeSources.Count > 0
            ? EdgeSources[0]
            : null;

        // WHY: In the simple-edge branch TEdgeKey is SimpleEdgeKey<TNodeKey>, which C# cannot express statically; the

        // typeof check makes the comparer conversion exact.

        EdgeComparer = true switch
        {
            _ when request.Binding.Descriptor.IsMultigraph && edge?.Key is { } edgeKey =>
                MySqlGraphCanonicalComparer<TEdgeKey>.Get(edgeKey),
            _ when typeof(TEdgeKey) == typeof(SimpleEdgeKey<TNodeKey>) => (IEqualityComparer<TEdgeKey>)SimpleEdgeKey
                .CreateComparer(NodeComparer),
            _ => EqualityComparer<TEdgeKey>.Default,
        };
    }

    internal MySqlGraphIdentityResolution<TGraphKey, TNodeKey, TEdgeKey> Identity { get; }
    internal IReadOnlyList<GraphSourceDescriptor> EdgeSources { get; }

    /// <summary>Gets a qualified edge-only interval without bypassing admission of any other owner.</summary>
    internal GraphRelationalIntervalPredicate? SingleEdgeInterval => EdgeSources is [var edge]
        ? _temporal?.SingleEdgeInterval(edge)
        : null;

    /// <summary>Gets only the actual temporal table owner's live SQL-root receipts, when selected.</summary>
    internal IReadOnlySet<Expression>? TemporalRoots => _temporal?.KnownRoots;

    IReadOnlyList<GraphSourceDescriptor> IGraphFeatureStructuralReadSource<TGraphKey, TNodeKey, TEdgeKey>
        .NodeSources => Identity.Nodes;

    IReadOnlyList<GraphSourceDescriptor> IGraphFeatureStructuralReadSource<TGraphKey, TNodeKey, TEdgeKey>
        .EdgeSources => EdgeSources;

    IGraphFeatureReadSource<TNodeKey> IGraphFeatureStructuralReadSource<TGraphKey, TNodeKey, TEdgeKey>.Features(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => Features(execution, cancellationToken);

    ValueTask<IGraphFeatureEdgeCursor<TNodeKey, TEdgeKey>>
        IGraphFeatureStructuralReadSource<TGraphKey, TNodeKey, TEdgeKey>.OpenFeatureEdgesAsync(
            TNodeKey canonicalNode,
            GraphTraversalDirection direction,
            Func<GraphSourceDescriptor, IReadOnlyList<GraphRoleDescriptor>> roles,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => OpenFeatureEdgesAsync(canonicalNode, direction, roles, execution, cancellationToken);

    public GraphReference<TGraphKey> Graph => _request.Binding.Graph;
    public GraphRules Rules => _request.Binding.Descriptor.Rules;
    public IEqualityComparer<TNodeKey> NodeComparer { get; }
    public IEqualityComparer<TEdgeKey> EdgeComparer { get; }

    public async ValueTask<GraphNodeInspection<TNodeKey>> InspectNodeAsync(
        TNodeKey key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var session = await SessionAsync(execution, cancellationToken)
            .ConfigureAwait(false);

        return await Identity
            .InspectAsync(key, session, cancellationToken)
            .ConfigureAwait(false);
    }

    void IGraphFeatureStructuralReadSource<TGraphKey, TNodeKey, TEdgeKey>.ValidatePathWindow(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => GetInitializedSession(execution, cancellationToken);

    public async ValueTask<IGraphEdgeCursor<TNodeKey, TEdgeKey>> OpenEdgesAsync(
        TNodeKey canonicalNode,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var session = await SessionAsync(execution, cancellationToken)
            .ConfigureAwait(false);

        if (!_pathsChecked)
        {
            _pathsChecked = true;

            if (!_borrowed
                && _request is GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey>
                {
                    Operation: GraphStructuralOperation.ShortestPath, Exploratory: false,
                })
            {
                _paths = GraphPathWindow<TNodeKey, TEdgeKey, byte>.Create(_request, this);
            }
        }

        if (_paths is not null
            && await _paths
                .TryOpenAsync(canonicalNode, direction, execution, cancellationToken)
                .ConfigureAwait(false) is { } cursor)
        {
            return cursor;
        }

        return _prefetch?.Take(canonicalNode, direction)
            ?? new MySqlGraphEdgeCursor<TGraphKey, TNodeKey, TEdgeKey>(
                _request,
                this,
                session,
                canonicalNode,
                direction);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var pathFailure = GraphReadCleanup.Capture(_paths, null);
        _paths = null;

        if (_session is { } session)
        {
            var prefetch = _prefetch;
            _prefetch = null;
            var failure = await GraphReadCleanup
                .CaptureAsync(prefetch, pathFailure)
                .ConfigureAwait(false);

            if (_temporal is { } temporal)
            {
                _temporal = null;

                try
                {
                    await temporal
                        .DisposeAsync()
                        .ConfigureAwait(false);
                }
                catch (Exception cleanup)
                {
                    failure = GraphReadCleanup.Combine(failure, cleanup);
                }
            }

            _session = null;
            _adjacency = null;

            if (!_borrowed)
            {
                try
                {
                    await session
                        .DisposeAsync()
                        .ConfigureAwait(false);
                }
                catch (Exception cleanup)
                {
                    failure = failure is null
                        ? cleanup
                        : new AggregateException(failure, cleanup);
                }
            }

            GraphReadCleanup.Throw(failure);
        }
    }

    /// <summary>Uses a compatible already-owned read session for composed or mutation-owned relations.</summary>
    internal void Borrow(
        MySqlGraphSession session
    )
    {
        if (_session is not null)
        {
            throw new InvalidOperationException("A read source already has its native owner.");
        }

        _session = session.ForBinding(_request.Binding.HostBinding);
        _borrowed = true;
    }

    /// <summary>Borrows the initialized read session for explicit bounded feature projections.</summary>
    internal MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey> Features(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => new(_request, this, GetInitializedSession(execution, cancellationToken));

    /// <summary>Opens the ordinary original cursor with an explicit selected-role payload.</summary>
    internal async ValueTask<IGraphFeatureEdgeCursor<TNodeKey, TEdgeKey>> OpenFeatureEdgesAsync(
        TNodeKey node,
        GraphTraversalDirection direction,
        Func<GraphSourceDescriptor, IReadOnlyList<GraphRoleDescriptor>> roles,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var session = await SessionAsync(execution, cancellationToken)
            .ConfigureAwait(false);

        var cursor = _prefetch?.Take(node, direction) as MySqlGraphEdgeCursor<TGraphKey, TNodeKey, TEdgeKey>
            ?? new MySqlGraphEdgeCursor<TGraphKey, TNodeKey, TEdgeKey>(_request, this, session, node, direction);

        cursor.SelectFeatures(roles);

        return cursor;
    }
}
