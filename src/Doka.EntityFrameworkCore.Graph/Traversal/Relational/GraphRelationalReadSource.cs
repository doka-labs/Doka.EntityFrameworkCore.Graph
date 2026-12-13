namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Adapts one graph read to bounded native EF projections under one qualified Host read view.</summary>
internal sealed partial class GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>
    : IGraphFeatureStructuralReadSource<TGraphKey, TNodeKey, TEdgeKey>, IGraphEdgePrefetchSource<TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private GraphRelationalAdjacencyRead<TGraphKey, TNodeKey, TEdgeKey>? _adjacency;
    private bool _adjacencyEligibilityKnown;
    private bool _adjacencyEligible;
    private bool _borrowed;
    private bool _disposed;
    private GraphPathWindow<TNodeKey, TEdgeKey, byte>? _paths;
    private bool _pathsChecked;
    private bool _qualified;
    private GraphRelationalReadSession? _session;

    internal GraphRelationalReadSource(
        GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphRelationalReadPlatform platform
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(platform);
        GraphRelationalQueryShape.Validate(request);
        Request = request;
        Platform = platform;
        Identity = new GraphRelationalIdentityResolution<TGraphKey, TNodeKey, TEdgeKey>(request);
        var nodes = Identity.Nodes;

        if (nodes.Count == 0
            || nodes[0].Key is not { } nodeKey)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "Graph reads require a complete mapped node population.");
        }

        NodeComparer = platform.CanonicalComparer<TNodeKey>(nodeKey);
        EdgeSources = Array.AsReadOnly(
            request
                .Binding
                .Descriptor
                .Sources
                .Where(source => source.Kind is GraphSourceKind.Edge)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());

        // WHY: In the simple-edge branch TEdgeKey is SimpleEdgeKey<TNodeKey>, which C# cannot express statically; the

        // typeof check makes the comparer conversion exact.

        EdgeComparer = true switch
        {
            _ when request.Binding.Descriptor.IsMultigraph && EdgeSources.Count > 0 => platform
                .CanonicalComparer<TEdgeKey>(
                    EdgeSources[0].Key
                    ?? throw new GraphMappingException("A multigraph edge requires a complete original key.")),
            _ when typeof(TEdgeKey) == typeof(SimpleEdgeKey<TNodeKey>) => (IEqualityComparer<TEdgeKey>)SimpleEdgeKey
                .CreateComparer(NodeComparer),
            _ => EqualityComparer<TEdgeKey>.Default,
        };
    }

    internal GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> Request { get; }

    internal GraphRelationalReadPlatform Platform { get; }
    internal GraphRelationalIdentityResolution<TGraphKey, TNodeKey, TEdgeKey> Identity { get; }
    internal IReadOnlyList<GraphSourceDescriptor> EdgeSources { get; }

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

    public GraphReference<TGraphKey> Graph => Request.Binding.Graph;
    public GraphRules Rules => Request.Binding.Descriptor.Rules;
    public IEqualityComparer<TNodeKey> NodeComparer { get; }
    public IEqualityComparer<TEdgeKey> EdgeComparer { get; }

    public async ValueTask<GraphNodeInspection<TNodeKey>> InspectNodeAsync(
        TNodeKey key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var session = await InitializeAsync(execution, cancellationToken)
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
        var session = await InitializeAsync(execution, cancellationToken)
            .ConfigureAwait(false);

        if (!_pathsChecked)
        {
            _pathsChecked = true;

            if (!_borrowed
                && Request is GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey>
                {
                    Operation: GraphStructuralOperation.ShortestPath, Exploratory: false,
                })
            {
                _paths = GraphPathWindow<TNodeKey, TEdgeKey, byte>.Create(Request, this);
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
            ?? new GraphRelationalEdgeCursor<TGraphKey, TNodeKey, TEdgeKey>(this, session, canonicalNode, direction);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var pathFailure = GraphReadCleanup.Capture(_paths, null);
        _paths = null;
        var session = _session;
        _session = null;
        _adjacency = null;

        var prefetch = _prefetch;
        _prefetch = null;
        var failure = await GraphReadCleanup
            .CaptureAsync(prefetch, pathFailure)
            .ConfigureAwait(false);

        try
        {
            await DisposeFeaturesAsync()
                .ConfigureAwait(false);
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        if (!_borrowed
            && session is not null)
        {
            failure = await GraphReadCleanup
                .CaptureAsync(session, failure)
                .ConfigureAwait(false);
        }

        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Qualifies covered adjacency only when a real traversal consumes candidate edges.</summary>
    internal async ValueTask<GraphRelationalAdjacencyRead<TGraphKey, TNodeKey, TEdgeKey>?> AdjacencyAsync(
        CancellationToken cancellationToken
    )
    {
        if (Request.Binding.Descriptor.Adjacency is null)
        {
            return null;
        }

        var session = _session
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "Initialize the existing graph read source before consuming its configured adjacency.");

        session.Validate(session.Execution, cancellationToken);

        if (!_adjacencyEligibilityKnown)
        {
            _adjacencyEligible = await GraphDerivedReadEligibility
                .CanUseAsync(
                    Request.Binding.HostBinding,
                    session.Execution,
                    cancellationToken)
                .ConfigureAwait(false);

            _adjacencyEligibilityKnown = true;
        }

        if (!_adjacencyEligible)
        {
            return null;
        }

        return _adjacency ??= await GraphRelationalAdjacencyRead<TGraphKey, TNodeKey, TEdgeKey>
            .OpenAsync(
                this,
                session,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Borrows only an already qualified operation session without changing its lifetime.</summary>
    internal void Borrow(
        GraphRelationalReadSession session
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(session);

        if (_session is not null
            || !ReferenceEquals(session.Context, Request.Binding.Context))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A relational source must borrow its actual context's single read owner.");
        }

        _session = session;
        _borrowed = true;
    }

    /// <summary>Qualifies membership and view once under the Core operation's existing execution clock.</summary>
    internal async ValueTask<GraphRelationalReadSession> InitializeAsync(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Request.Binding.Validate();

        if (_session is { } current)
        {
            current.Validate(execution, cancellationToken);

            if (!_qualified)
            {
                await current
                    .RequireReadViewAsync(Identity.ConsumedEntities(), cancellationToken)
                    .ConfigureAwait(false);

                await Identity
                    .QualifyNativeDomainsAsync(current, Platform, cancellationToken)
                    .ConfigureAwait(false);

                await Identity
                    .RequireGraphAsync(current, cancellationToken)
                    .ConfigureAwait(false);

                _qualified = true;
            }

            await InitializeTemporalAsync(current, cancellationToken)
                .ConfigureAwait(false);

            return current;
        }

        var session = await Platform
            .OpenSessionAsync(Request.Binding.HostBinding, execution, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            session.Validate(execution, cancellationToken);
            await session
                .RequireReadViewAsync(Identity.ConsumedEntities(), cancellationToken)
                .ConfigureAwait(false);

            await Identity
                .QualifyNativeDomainsAsync(session, Platform, cancellationToken)
                .ConfigureAwait(false);

            await Identity
                .RequireGraphAsync(session, cancellationToken)
                .ConfigureAwait(false);

            _session = session;
            _qualified = true;
            await InitializeTemporalAsync(session, cancellationToken)
                .ConfigureAwait(false);

            return session;
        }
        catch (Exception primary)
        {
            _session = null;
            _qualified = false;
            GraphReadCleanup.Throw(
                await GraphReadCleanup
                    .CaptureAsync(session, primary)
                    .ConfigureAwait(false));

            throw;
        }
    }

    /// <summary>Returns the exact initialized owner without acquiring another connection or execution.</summary>
    internal GraphRelationalReadSession GetInitializedSession(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Request.Binding.Validate();
        var session = _session
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "Initialize the graph source before requesting its native read owner.");

        session.Validate(execution, cancellationToken);

        return session;
    }
}
