namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalIdentityResolution<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Checks the declared mapped graph population without introducing a fixed-instance registry.</summary>
    internal async Task RequireGraphAsync(
        GraphRelationalReadSession session,
        CancellationToken cancellationToken
    )
    {
        if (_instances.Length == 0)
        {
            return;
        }

        foreach (var instance in _instances)
        {
            var root = Root(instance);
            var query = GraphRelationalSourceQuery.Select<bool>(
                root,
                Expression.Lambda(Expression.Constant(true), Expression.Parameter(root.ElementType, "instance")));

            var exists = await query
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false);

            session.Validate(session.Execution, cancellationToken);

            if (exists)
            {
                return;
            }
        }

        throw new GraphReferenceException(
            GraphReferenceRole.Graph,
            "The required graph instance is absent from its mapped population.");
    }

    /// <summary>
    /// Looks up every relevant source in one compatible view; admission never hides required membership.
    /// </summary>
    internal async ValueTask<GraphNodeInspection<TNodeKey>> InspectAsync(
        TNodeKey key,
        GraphRelationalReadSession session,
        CancellationToken cancellationToken
    )
    {
        GraphRelationalNodeRow<TNodeKey>? found = null;
        GraphSourceDescriptor? foundSource = null;
        var ownsFound = false;

        try
        {
            foreach (var source in _nodes)
            {
                var query = NodeQuery(source, key);
                using var rows = await GraphRelationalRows<GraphRelationalNodeRow<TNodeKey>>
                    .ReadAsync(
                        query,
                        session.Execution,
                        2,
                        cancellationToken)
                    .ConfigureAwait(false);

                session.Validate(session.Execution, cancellationToken);

                if (rows is null
                    || rows.Count == 0)
                {
                    continue;
                }

                var duplicate = rows.Count > 1
                    || (rows.Capacity == 1
                        && await query
                            .Take(2)
                            .CountAsync(cancellationToken)
                            .ConfigureAwait(false)
                        > 1);

                session.Validate(session.Execution, cancellationToken);

                if (duplicate
                    || (found is not null
                        && !await SameOriginalAsync(
                                foundSource!,
                                found.Locator,
                                source,
                                rows[0].Locator,
                                session,
                                cancellationToken)
                            .ConfigureAwait(false)))
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.SourceIdentityConflict,
                        "Different original rows claim the same complete graph node identity.");
                }

                if (found is null)
                {
                    found = rows.DetachFirst();
                    foundSource = source;
                    ownsFound = true;
                }
                else
                {
                    found = found with { Admitted = found.Admitted || rows[0].Admitted };
                }
            }

            return found is null
                ? default
                : new GraphNodeInspection<TNodeKey>(found.Key, found.Admitted);
        }
        finally
        {
            if (ownsFound)
            {
                session.Execution.Release(1);
            }
        }
    }

    /// <summary>Selects the source rows that claim the complete canonical key, with admission and locator.</summary>
    private IQueryable<GraphRelationalNodeRow<TNodeKey>> NodeQuery(
        GraphSourceDescriptor source,
        TNodeKey key
    )
    {
        var keyBinding = source.Key!;
        var row = Expression.Parameter(source.Metadata.ClrType, "node");
        var predicate = GraphRelationalProjection.EqualComponents(
            keyBinding,
            row,
            GraphRelationalProjection.Split(keyBinding, key));

        var root = GraphRelationalSourceQuery.Where(Root(source), Expression.Lambda(predicate, row));
        var locator = GraphRelationalSourceQuery.Locator(source);
        var projection = Expression.New(
            typeof(GraphRelationalNodeRow<TNodeKey>)
                .GetConstructors()
                .Single(),
            GraphRelationalProjection.ReadKey(keyBinding, row),
            ServerNodeAdmission(source, row),
            GraphRelationalProjection.Locator(row, locator));

        return GraphRelationalSourceQuery.Select<GraphRelationalNodeRow<TNodeKey>>(
            root,
            Expression.Lambda(projection, row));
    }

    internal IQueryable Root(
        GraphSourceDescriptor source
    ) => GraphRelationalSourceQuery.Root(_context, source, _request.Binding.GraphInstance, _nativeDomains);

    /// <summary>
    /// Selects incident originals using mapped native atoms rather than comparing constructed CLR keys.
    /// </summary>
    internal Expression Matches(
        GraphKeyDescriptor endpoint,
        Expression edge,
        TNodeKey canonical
    )
    {
        if (endpoint.BindingKind is GraphEndpointBindingKind.Direct)
        {
            return GraphRelationalProjection.EqualComponents(
                endpoint,
                edge,
                GraphRelationalProjection.Split(endpoint, canonical));
        }

        Expression result = Expression.Constant(false);

        foreach (var source in _nodes)
        {
            if (source.Path != endpoint.PrincipalSourcePath)
            {
                continue;
            }

            var key = source.Key
                ?? throw new GraphMappingException(
                    GraphMappingFailureReason.InvalidManifest,
                    "A resolved endpoint population has no complete canonical key binding.");

            var node = Expression.Parameter(source.Metadata.ClrType, "anchor");
            var match = GraphRelationalProjection.EqualComponents(
                key,
                node,
                GraphRelationalProjection.Split(key, canonical));

            for (var component = 0; component < endpoint.DependentForeignKey.Count; component++)
            {
                match = Expression.AndAlso(
                    match,
                    GraphRelationalProjection.Equal(
                        GraphRelationalProjection.Property(edge, endpoint.DependentForeignKey[component]),
                        GraphRelationalProjection.Property(node, endpoint.PrincipalKey[component])));
            }

            result = Expression.OrElse(
                result,
                GraphRelationalSourceQuery.Any(Root(source), Expression.Lambda(match, node)));
        }

        return result;
    }

    /// <summary>
    /// Builds endpoint membership, stored representation and admission as native correlated scalar projections.
    /// </summary>
    internal EndpointProjection Endpoint(
        GraphKeyDescriptor endpoint,
        Expression edge
    )
    {
        Expression exists = Expression.Constant(false);
        Expression admitted = Expression.Constant(false);

        // WHY: A canonical composite is not itself a mapped scalar. A captured,
        // inert default follows EF's parameter pipeline without invoking a key constructor.
        var key = GraphRelationalProjection.Parameter(default(TNodeKey), typeof(TNodeKey));
        Expression claims = Expression.Constant(0);

        for (var index = _nodes.Length - 1; index >= 0; index--)
        {
            var source = _nodes[index];

            if (endpoint.PrincipalSourcePath is { } selected
                && selected != source.Path)
            {
                continue;
            }

            var node = Expression.Parameter(source.Metadata.ClrType, "principal");
            var match = GraphRelationalEndpointMembership.Match(endpoint, source, edge, node);

            var root = GraphRelationalSourceQuery.Where(Root(source), Expression.Lambda(match, node));
            var present = GraphRelationalSourceQuery.Any(root);
            var nodeKey = source.Key!;
            var components = new Dictionary<string, Expression>(StringComparer.Ordinal);

            // WHY: Keep ordered index access to compose selected endpoint membership in its frozen source and
            // coordinate order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var component = 0; component < nodeKey.Properties.Count; component++)
            {
                components.Add(
                    nodeKey.Properties[component].Name,
                    GraphRelationalSourceQuery.First(
                        root,
                        Expression.Lambda(
                            GraphRelationalProjection.Property(node, nodeKey.Properties[component]),
                            node)));
            }

            var nativeKey = new NativeComponents(node, components).Visit(
                GraphRelationalProjection.ReadKey(nodeKey, node));

            key = Expression.Condition(present, nativeKey, key);
            exists = Expression.OrElse(exists, present);
            admitted = Expression.OrElse(
                admitted,
                GraphRelationalSourceQuery.Any(
                    root,
                    Expression.Lambda(NodeAdmission(source, node), node)));

            claims = Expression.Add(
                claims,
                Expression.Call(
                    typeof(Queryable),
                    nameof(Queryable.Count),
                    [root.ElementType],
                    root.Expression));
        }

        if (_nodes.Length > 1)
        {
            // WHY: Participation aliases may represent one physical principal. Preserve the
            // existing single-source count path and use the shared native ambiguity contract
            // only when several source populations can contribute claims.
            claims = GraphRelationalEndpointMembership.Bind(_nodes, endpoint, edge, Root)
                .Claims;
        }

        return new EndpointProjection(key, exists, admitted, claims);
    }

    /// <summary>Shares the source's actual native graph coordinates with result and admission predicates.</summary>
    internal Expression GraphReference(
        GraphSourceDescriptor source,
        Expression row
    ) => source.GraphKey is { } key
        ? GraphRelationalProjection.BoundGraphReference(
            _request.Binding.Graph,
            GraphRelationalProjection.ReadKey(key, row))
        : GraphRelationalProjection.Parameter(_request.Binding.Graph, typeof(GraphReference<TGraphKey>));

    internal sealed record EndpointProjection(
        Expression Key,
        Expression Exists,
        Expression Admitted,
        Expression Claims
    );
}
