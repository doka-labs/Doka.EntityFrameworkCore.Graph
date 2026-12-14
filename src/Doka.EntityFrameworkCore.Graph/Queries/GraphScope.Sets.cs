namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphScope<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Selects the participating node population independently of traversal admission.</summary>
    /// <value>The typed native population query; accessing it performs no data IO.</value>
    public GraphNodeQuery<TGraphKey, TNodeKey> Nodes
    {
        get
        {
            var request = CreateSetRequest(GraphSetKind.Nodes, [], null, false, GraphTraversalDirection.Forward);

            return NodeQuery(request);
        }
    }

    /// <summary>Selects original edge identities independently of traversal admission.</summary>
    /// <value>The typed native original-edge population; accessing it performs no data IO.</value>
    public GraphQuery<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> Edges
        => SetQuery<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>(
            CreateSetRequest(GraphSetKind.Edges, [], null, false, GraphTraversalDirection.Forward));

    /// <summary>Addresses an existing qualified Host query from this scope's borrowed context.</summary>
    /// <typeparam name="THost">The Host output shape.</typeparam>
    /// <param name="source">The qualified Host query.</param>
    /// <returns>The same source after validating context ownership, without IO.</returns>
    public IQueryable<THost> Host<THost>(
        IQueryable<THost> source
    )
    {
        var request = CreateSetRequest(GraphSetKind.Nodes, [], null, false, GraphTraversalDirection.Forward);
        CreateSetPlan<NodeReference<TGraphKey, TNodeKey>>(request)
            .RequireHost(source);

        return source;
    }

    /// <summary>Selects distinct nodes reachable from a required anchor.</summary>
    /// <param name="start">The required complete anchor key.</param>
    /// <returns>The forward reached-node description.</returns>
    public GraphReachableQuery<TGraphKey, TNodeKey> ReachableFrom(
        TNodeKey start
    ) => Reachable([Required(start)], GraphTraversalDirection.Forward, false);

    /// <summary>Selects distinct nodes that can reach a required anchor.</summary>
    /// <param name="target">The required complete anchor key.</param>
    /// <returns>The reverse reached-node description.</returns>
    public GraphReachableQuery<TGraphKey, TNodeKey> ReachableTo(
        TNodeKey target
    ) => Reachable([Required(target)], GraphTraversalDirection.Reverse, false);

    /// <summary>Selects the distinct union reachable from multiple required anchors.</summary>
    /// <param name="starts">The complete required anchor keys.</param>
    /// <returns>The reached-node union.</returns>
    public GraphReachableQuery<TGraphKey, TNodeKey> ReachableFrom(
        IReadOnlyList<TNodeKey> starts
    ) => Reachable(Required(starts), GraphTraversalDirection.Forward, false);

    /// <summary>Selects the distinct union that can reach multiple required anchors.</summary>
    /// <param name="targets">The complete required anchor keys.</param>
    /// <returns>The reverse reached-node union.</returns>
    public GraphReachableQuery<TGraphKey, TNodeKey> ReachableTo(
        IReadOnlyList<TNodeKey> targets
    ) => Reachable(Required(targets), GraphTraversalDirection.Reverse, false);

    /// <summary>Selects reachable pairs whose origins satisfy a native population predicate.</summary>
    /// <param name="sourceNodes">The native origin selection, distinct from traversal admission.</param>
    /// <returns>The reachable origin/destination relation.</returns>
    public GraphConnectionQuery<TGraphKey, TNodeKey> ConnectionsFrom(
        Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>> sourceNodes
    ) => Connections(sourceNodes, GraphTraversalDirection.Forward, GraphSelfPairs.Excluded);

    /// <summary>Selects reachable pairs whose destinations satisfy a native population predicate.</summary>
    /// <param name="targetNodes">The native destination selection.</param>
    /// <returns>The reachable origin/destination relation.</returns>
    public GraphConnectionQuery<TGraphKey, TNodeKey> ConnectionsTo(
        Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>> targetNodes
    ) => Connections(targetNodes, GraphTraversalDirection.Reverse, GraphSelfPairs.Excluded);

    /// <summary>Selects distinct direct successors under traversal admission.</summary>
    /// <param name="start">The required anchor.</param>
    /// <returns>The direct successor set.</returns>
    public GraphNodeQuery<TGraphKey, TNodeKey> OutgoingNeighborsOf(
        TNodeKey start
    ) => NodeQuery(
        CreateSetRequest(
            GraphSetKind.Neighbors,
            [Required(start)],
            null,
            false,
            GraphTraversalDirection.Forward));

    /// <summary>Selects distinct direct predecessors under traversal admission.</summary>
    /// <param name="target">The required anchor.</param>
    /// <returns>The direct predecessor set.</returns>
    public GraphNodeQuery<TGraphKey, TNodeKey> IncomingNeighborsOf(
        TNodeKey target
    ) => NodeQuery(
        CreateSetRequest(
            GraphSetKind.Neighbors,
            [Required(target)],
            null,
            false,
            GraphTraversalDirection.Reverse));

    /// <summary>Selects original edges usable directly from the required anchor with actual orientation.</summary>
    /// <param name="start">The required anchor.</param>
    /// <returns>The oriented original edges.</returns>
    public GraphQuery<GraphStep<TGraphKey, TNodeKey, TEdgeKey>> OutgoingOrientedEdgesOf(
        TNodeKey start
    ) => OrientedEdges(start, GraphTraversalDirection.Forward);

    /// <summary>Selects original edges usable directly into the required anchor with actual orientation.</summary>
    /// <param name="target">The required anchor.</param>
    /// <returns>The oriented original edges.</returns>
    public GraphQuery<GraphStep<TGraphKey, TNodeKey, TEdgeKey>> IncomingOrientedEdgesOf(
        TNodeKey target
    ) => OrientedEdges(target, GraphTraversalDirection.Reverse);

    /// <summary>Selects original edge references usable from the required anchor.</summary>
    /// <param name="start">The required anchor.</param>
    /// <returns>The original edge references preserving multigraph identities.</returns>
    public GraphQuery<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> OutgoingEdgesOf(
        TNodeKey start
    ) => OutgoingOrientedEdgesOf(start)
        .Select(step => step.Edge);

    /// <summary>Selects original edge references usable into the required anchor.</summary>
    /// <param name="target">The required anchor.</param>
    /// <returns>The original edge references preserving multigraph identities.</returns>
    public GraphQuery<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> IncomingEdgesOf(
        TNodeKey target
    ) => IncomingOrientedEdgesOf(target)
        .Select(step => step.Edge);

    private GraphQuery<GraphStep<TGraphKey, TNodeKey, TEdgeKey>> OrientedEdges(
        TNodeKey anchor,
        GraphTraversalDirection direction
    ) => SetQuery<GraphStep<TGraphKey, TNodeKey, TEdgeKey>>(
        CreateSetRequest(GraphSetKind.OrientedEdges, [Required(anchor)], null, false, direction));

    private GraphReachableQuery<TGraphKey, TNodeKey> Reachable(
        IReadOnlyList<TNodeKey> anchors,
        GraphTraversalDirection direction,
        bool include
    )
    {
        var request = CreateSetRequest(GraphSetKind.Reachable, anchors, null, include, direction);
        var connections = CreateSetRequest(GraphSetKind.ReachableConnections, anchors, null, include, direction);

        return new GraphReachableQuery<TGraphKey, TNodeKey>(
            CreateSetPlan<NodeReference<TGraphKey, TNodeKey>>(request),
            new EntityProjection(request),
            value => Reachable(anchors, direction, value),
            () => SetQuery<GraphConnection<TGraphKey, TNodeKey>>(connections));
    }

    private GraphConnectionQuery<TGraphKey, TNodeKey> Connections(
        Expression<Func<NodeReference<TGraphKey, TNodeKey>, bool>> predicate,
        GraphTraversalDirection direction,
        GraphSelfPairs selfPairs
    )
    {
        ArgumentNullException.ThrowIfNull(predicate);
        var request = CreateSetRequest(
            GraphSetKind.Connections,
            [],
            predicate,
            selfPairs is GraphSelfPairs.All,
            direction,
            selfPairs is GraphSelfPairs.Cyclic);

        var plan = CreateSetPlan<GraphConnectionPair<TGraphKey, TNodeKey>>(request);

        if (request.Binding.Options.Algorithms?.ExistentialStrategy is GraphExistentialStrategy.CommonReverse)
        {
            plan = plan.WithExistential(new GraphConnectionExistential<TGraphKey, TNodeKey, TEdgeKey>(request));
        }

        return new GraphConnectionQuery<TGraphKey, TNodeKey>(
            plan,
            selfPairs,
            value => Connections(predicate, direction, value));
    }

    private GraphNodeQuery<TGraphKey, TNodeKey> NodeQuery(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request
    ) => new(CreateSetPlan<NodeReference<TGraphKey, TNodeKey>>(request), new EntityProjection(request));

    private GraphQuery<T> SetQuery<T>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request
    ) => new(CreateSetPlan<T>(request));

    private GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> CreateSetRequest(
        GraphSetKind kind,
        IReadOnlyList<TNodeKey> anchors,
        LambdaExpression? predicate,
        bool include,
        GraphTraversalDirection direction,
        bool cyclicSelfPairs = false
    )
    {
        Binding.Validate();
        var binding = new GraphExecutionBinding<TGraphKey>(Binding, _identity.Reference, _options);
        var population = kind is GraphSetKind.Nodes or GraphSetKind.Edges;

        return new GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            kind,
            anchors,
            predicate,
            include,
            _explicitStructural,
            population
                ? []
                : _nodePredicates,
            population
                ? []
                : _edgePredicates,
            population
                ? []
                : _nodeDataPredicates,
            population
                ? []
                : _edgeDataPredicates,
            direction,
            _asOfUtc,
            cyclicSelfPairs: cyclicSelfPairs);
    }

    private GraphQueryPlan<T> CreateSetPlan<T>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
    {
        var root = SetRoot(request);
        var expressions = SetExpressions(request);
        var provider = request.Binding.Context.GetService<IAsyncQueryProvider>();

        var descriptor = request.Binding.Descriptor;
        var graphKey = descriptor.Sources.FirstOrDefault(source => source.Kind is GraphSourceKind.Instance)
                ?.GraphKey
            ?? descriptor
                .Sources
                .Select(source => source.GraphKey)
                .FirstOrDefault(key => key is not null);

        var nodeKey = descriptor.Sources
            .First(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            .Key!;

        var mappingFingerprint = new Lazy<string>(() => Convert.ToHexString(
            SHA256.HashData(
                Encoding.UTF8.GetBytes(
                    GraphManifestCodeGenerator.Generate([descriptor])))));

        string KeyFingerprint()
        {
            var graphValues = graphKey is { } mapped
                ? GraphQueryKeyBinding.Read(mapped, request.Binding.Graph.Key)
                : GraphQueryKeyBinding.ReadFixed(descriptor.NativeFacts?.FixedInstanceKey, request.Binding.Graph.Key);

            var fingerprint = new StringBuilder(GraphQueryFingerprint.CreateKeyBinding(graphValues));

            // WHY: Append indexed anchor bindings in request order to preserve the description fingerprint.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < request.Anchors.Count; index++)
            {
                fingerprint.Append(
                    GraphQueryFingerprint.CreateKeyBinding(
                        GraphQueryKeyBinding.Read(nodeKey, request.Anchors[index])));
            }

            return fingerprint.ToString();
        }

        return new GraphQueryPlan<T>(
            request.Binding.Options,
            request.Binding.Context,
            provider,
            root,
            expressions,
            repeated =>
            {
                request.Binding.Validate();

                if (repeated)
                {
                    request
                        .Binding
                        .ResolveExecutor()
                        .RequireRepeatedReferences(request.Binding.HostBinding);
                }
            },
            operation => request
                .Binding
                .ResolveExecutor()
                .QualifySet(request, operation),
            (context, cancellationToken) => request
                .Binding
                .ResolveExecutor()
                .OpenSetAsync<TGraphKey, TNodeKey, TEdgeKey, T>(request, context, cancellationToken),
            mappingFingerprint,
            source => request
                .Binding
                .ResolveExecutor()
                .QualifyHost(request, source),
            (source, context, cancellationToken) => new ValueTask(
                request
                    .Binding
                    .ResolveExecutor()
                    .PrepareHostAsync(request, source, context, cancellationToken)),
            (query, context, cancellationToken) => new ValueTask(
                request
                    .Binding
                    .ResolveExecutor()
                    .PrepareResultQueryAsync(request, query, context, cancellationToken)),
            () => request
                .Binding
                .ResolveExecutor()
                .DescribeSet<TGraphKey, TNodeKey, TEdgeKey, T>(request),
            KeyFingerprint);
    }

    /// <summary>Builds the length-prefixed cache root of one set request over its actual store address.</summary>
    private string SetRoot(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
    {
        var domain = Binding.ReferenceDomain;
        var address = domain.StoreAddress;
        var fields = new[]
        {
            domain.DefinitionIdentity,
            address.Format.ToString(CultureInfo.InvariantCulture),
            address.Provider,
            address.Transport,
            address.Endpoint,
            address.Port?.ToString(CultureInfo.InvariantCulture)
            ?? "",
            address.Database,
            request.Kind.ToString(),
            request.Direction.ToString(),
            request.IncludeAnchor.ToString(),
            request.CyclicSelfPairs.ToString(),
            request.ExplicitStructural.ToString(),
            request.AsOfUtc?.Ticks.ToString(CultureInfo.InvariantCulture) ?? "",
            typeof(TGraphKey).FullName ?? "",
            typeof(TNodeKey).FullName ?? "",
            typeof(TEdgeKey).FullName ?? "",
        };

        var root = string.Concat(
            fields.Select(value => value.Length.ToString(CultureInfo.InvariantCulture)
                + ":"
                + value));

        return root;
    }

    private static ReadOnlyCollection<LambdaExpression> SetExpressions(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
    {
        List<LambdaExpression> expressions = [];

        if (request.AnchorPredicate is { } predicate)
        {
            expressions.Add(predicate);
        }

        expressions.AddRange(request.NodePredicates);
        expressions.AddRange(request.EdgePredicates);
        expressions.AddRange(request.NodeDataPredicates.Select(value => value.Predicate));
        expressions.AddRange(request.EdgeDataPredicates.Select(value => value.Predicate));

        return expressions.AsReadOnly();
    }

    private static TNodeKey Required(
        TNodeKey key
    )
    {
        ArgumentNullException.ThrowIfNull(key);

        return key;
    }

    private static ReadOnlyCollection<TNodeKey> Required(
        IReadOnlyList<TNodeKey> keys
    )
    {
        ArgumentNullException.ThrowIfNull(keys);
        var copy = keys.ToArray();

        foreach (var key in copy)
        {
            ArgumentNullException.ThrowIfNull(key);
        }

        return Array.AsReadOnly(copy);
    }

    private sealed class EntityProjection : GraphNodeEntityProjection<TGraphKey, TNodeKey>
    {
        private readonly GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> _request;

        internal EntityProjection(
            GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request
        )
        {
            _request = request;
        }

        internal override GraphQueryRelation<TEntity> Project<TEntity>(
            GraphQueryRelation<NodeReference<TGraphKey, TNodeKey>> nodes
        ) => _request
            .Binding
            .ResolveExecutor()
            .SelectNodeEntities<TGraphKey, TNodeKey, TEdgeKey, TEntity>(_request, nodes);
    }
}
