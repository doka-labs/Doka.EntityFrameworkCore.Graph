namespace Doka.EntityFrameworkCore.Graph.MySql;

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

    public async ValueTask<IGraphEdgeCursor<TNodeKey, TEdgeKey>> OpenEdgesAsync(
        TNodeKey canonicalNode,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var session = await SessionAsync(execution, cancellationToken)
            .ConfigureAwait(false);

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

        if (_session is { } session)
        {
            var prefetch = _prefetch;
            _prefetch = null;
            var failure = await GraphReadCleanup
                .CaptureAsync(prefetch, null)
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

    /// <summary>Initializes membership independently of optional source or target operands.</summary>
    internal async ValueTask<MySqlGraphSession> InitializeAsync(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var session = await SessionAsync(execution, cancellationToken)
            .ConfigureAwait(false);

        await session
            .RuntimeFacts
            .EnsureTransactionalAsync(session, Identity.ConsumedEntities(), cancellationToken)
            .ConfigureAwait(false);

        await Identity
            .RequireGraphAsync(session, cancellationToken)
            .ConfigureAwait(false);

        await InitializeTemporalAsync(session, cancellationToken)
            .ConfigureAwait(false);

        return session;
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

    private async ValueTask InitializeTemporalAsync(
        MySqlGraphSession session,
        CancellationToken cancellationToken
    )
    {
        if (_request.AsOfUtc is not null
            && _temporal is null)
        {
            _temporal = await MySqlGraphTemporalAdmission<TGraphKey, TNodeKey, TEdgeKey>
                .OpenAsync(
                    _request,
                    this,
                    session,
                    cancellationToken)
                .ConfigureAwait(false);

            Identity.UseTemporalAdmission(_temporal.Predicate);

            if (!session.RuntimeFacts.IsMariaDb)
            {
                Identity.UseTemporalPairAdmission(_temporal.EndpointMask);
            }
        }
    }

    /// <summary>Qualifies derived reads only when an actual traversal needs edge candidates.</summary>
    internal async ValueTask<MySqlGraphAdjacencyRead?> AdjacencyAsync(
        CancellationToken cancellationToken
    )
    {
        if (_request.Binding.Descriptor.Adjacency is null)
        {
            return null;
        }

        var session = _session
            ?? throw new InvalidOperationException("Adjacency requires the initialized operation session.");

        if (!_adjacencyEligibilityKnown)
        {
            _adjacencyEligible = await GraphDerivedReadEligibility
                .CanUseAsync(
                    _request.Binding.HostBinding,
                    session.Execution,
                    cancellationToken)
                .ConfigureAwait(false);

            _adjacencyEligibilityKnown = true;
        }

        if (!_adjacencyEligible)
        {
            return null;
        }

        return _adjacency ??= await MySqlGraphAdjacencyRead
            .OpenAsync(
                session,
                _request.Binding.GraphInstance,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Checks only real consumed metadata; successful construction does not certify native translation.
    /// </summary>
    internal static void ValidateShape(
        GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
    {
        request.Binding.Validate();
        var descriptor = request.Binding.Descriptor;
        var nodes = descriptor
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            .ToArray();

        if (nodes.Length == 0)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "Structural execution requires a mapped node population.");
        }

        // WHY: ValidateShape checks descriptor.Sources in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < descriptor.Sources.Count; index++)
        {
            var source = descriptor.Sources[index];

            if (source.Kind is not (GraphSourceKind.Instance
                or GraphSourceKind.Node
                or GraphSourceKind.HostNode
                or GraphSourceKind.Edge))
            {
                continue;
            }

            if (source.Kind is not GraphSourceKind.Instance)
            {
                _ = MySqlGraphSourceQuery.Locator(source);
            }

            if (source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode
                && source.Key?.Read is null)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "The node population has no complete canonical key projection.");
            }

            if (source.Kind is GraphSourceKind.Edge)
            {
                if (source.SourceKey is null
                    || source.TargetKey is null
                    || (descriptor.IsMultigraph && source.Key?.Read is null))
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.UnsupportedCombination,
                        "The edge source has no complete native identity or endpoint binding.");
                }

                foreach (var endpoint in new[] { source.SourceKey, source.TargetKey })
                {
                    if (endpoint.BindingKind is GraphEndpointBindingKind.PrincipalJoin
                        && (endpoint.PrincipalSourcePath is null
                            || endpoint.DependentForeignKey.Count == 0
                            || endpoint.DependentForeignKey.Count != endpoint.PrincipalKey.Count))
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.QualificationUndetermined,
                            "The joined endpoint lacks its qualified physical and canonical principal tuples.");
                    }
                }
            }
        }
    }

    /// <summary>
    /// Returns the already initialized session without opening, reopening or transferring its ownership.
    /// </summary>
    /// <remarks>The coordinator resolves every required operand before borrowing the session for worksets.</remarks>
    internal MySqlGraphSession GetInitializedSession(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _request.Binding.Validate();
        var session = _session
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "Initialize the graph read source before requesting its native session.");

        if (!ReferenceEquals(session.Execution, execution))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A native graph source cannot be reused by another logical execution.");
        }

        session.Validate(cancellationToken);

        return session;
    }

    /// <summary>Acquires native ownership lazily after the core has started its one actual execution clock.</summary>
    private async ValueTask<MySqlGraphSession> SessionAsync(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _request.Binding.Validate();

        if (_session is not null)
        {
            var current = GetInitializedSession(execution, cancellationToken);

            if (_request.AsOfUtc is not null
                && _temporal is null)
            {
                await current
                    .RuntimeFacts
                    .EnsureTransactionalAsync(
                        current,
                        Identity.ConsumedEntities(),
                        cancellationToken)
                    .ConfigureAwait(false);

                await Identity
                    .RequireGraphAsync(current, cancellationToken)
                    .ConfigureAwait(false);
            }

            await InitializeTemporalAsync(current, cancellationToken)
                .ConfigureAwait(false);

            return current;
        }

        var session = await MySqlGraphSession
            .OpenAsync(
                _request.Binding.HostBinding,
                execution,
                true,
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            await session
                .RuntimeFacts
                .EnsureTransactionalAsync(
                    session,
                    Identity.ConsumedEntities(),
                    cancellationToken)
                .ConfigureAwait(false);

            await Identity
                .RequireGraphAsync(session, cancellationToken)
                .ConfigureAwait(false);

            _session = session;
            await InitializeTemporalAsync(session, cancellationToken)
                .ConfigureAwait(false);

            return session;
        }
        catch (Exception primary)
        {
            _session = null;

            try
            {
                await session
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(primary, cleanup);
            }

            throw;
        }
    }
}
