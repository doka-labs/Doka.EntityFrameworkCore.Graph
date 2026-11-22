namespace Doka.EntityFrameworkCore.Graph;

/// <summary>
/// Resolves native population identity before returning stable canonical keys to in-memory algorithms.
/// </summary>
internal sealed class GraphRelationalIdentityResolution<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly DbContext _context;
    private readonly GraphSourceDescriptor[] _instances;
    private readonly GraphSourceDescriptor[] _nodes;
    private readonly GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> _request;
    private Func<GraphSourceDescriptor, IQueryable>? _currentRoots;
    private GraphRelationalNativeGraphDomains? _nativeDomains;
    private Func<GraphSourceDescriptor, Expression, Expression>? _temporalAdmission;

    internal GraphRelationalIdentityResolution(
        GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
    {
        _request = request;
        _context = request.Binding.Context;
        _nodes = request
            .Binding
            .Descriptor
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        _instances = request
            .Binding
            .Descriptor
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Instance)
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    internal IReadOnlyList<GraphSourceDescriptor> Nodes => _nodes;

    /// <summary>Gets only closed scalar roots owned by this current graph-domain preparation.</summary>
    internal IReadOnlySet<Expression>? NativeDomainRoots => _nativeDomains?.KnownRoots;

    /// <summary>Prepares native virtual text equality before any graph or source membership decision.</summary>
    internal async ValueTask QualifyNativeDomainsAsync(
        GraphRelationalReadSession session,
        GraphRelationalReadPlatform platform,
        CancellationToken cancellationToken
    )
    {
        _nativeDomains ??= await GraphRelationalNativeGraphDomains
            .OpenAsync(
                session,
                _request.Binding.Descriptor,
                _request.Binding.Graph.Key,
                platform,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Adds only an explicitly selected feature population to the same native graph domain.</summary>
    internal async ValueTask QualifyNativeSourceAsync(
        GraphSourceDescriptor source,
        GraphRelationalReadSession session,
        GraphRelationalReadPlatform platform,
        CancellationToken cancellationToken
    )
    {
        if (_nativeDomains is not null)
        {
            await _nativeDomains
                .PrepareSourceAsync(source, cancellationToken)
                .ConfigureAwait(false);
        }
        else if (GraphRelationalNativeGraphDomains.Needs(source))
        {
            _nativeDomains = await GraphRelationalNativeGraphDomains
                .OpenAsync(
                    session,
                    _request.Binding.Descriptor,
                    _request.Binding.Graph.Key,
                    platform,
                    cancellationToken,
                    source)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Resolves inert virtual-domain markers only after the selected source has qualified its view.</summary>
    internal IQueryable BindNativeDomains(
        IQueryable query
    ) => _nativeDomains is null
        ? query
        : GraphRelationalNativeGraphDomains.Bind(query, _nativeDomains);

    /// <summary>Consumes actual prepared locking roots supplied by the same mutation owner.</summary>
    internal void UseCurrentRoots(
        Func<GraphSourceDescriptor, IQueryable> roots
    ) => _currentRoots = roots;

    internal void UseTemporalAdmission(
        Func<GraphSourceDescriptor, Expression, Expression> admission
    ) => _temporalAdmission = admission;

    /// <summary>Checks the declared mapped graph population without introducing a fixed-instance registry.</summary>
    internal async ValueTask RequireGraphAsync(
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

                var query = GraphRelationalSourceQuery.Select<GraphRelationalNodeRow<TNodeKey>>(
                    root,
                    Expression.Lambda(projection, row));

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

    internal IQueryable Root(
        GraphSourceDescriptor source
    ) => _currentRoots?.Invoke(source)
        ?? GraphRelationalSourceQuery.Root(_context, source, _request.Binding.Graph.Key, _nativeDomains);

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

    private void AddGraphMembers(
        Dictionary<string, Expression> members,
        GraphSourceDescriptor source,
        Expression row
    )
    {
        members["Graph"] = GraphReference(source, row);
        members["Graph.Key"] = source.GraphKey is { } key
            ? GraphRelationalProjection.ReadKey(key, row)
            : GraphRelationalProjection.Parameter(_request.Binding.Graph.Key, typeof(TGraphKey));

        if (source.GraphKey is not { } scope)
        {
            return;
        }

        foreach (var component in scope.Components.Where(component => component.Path.Count != 0))
        {
            members["Graph.Key." + string.Join(".", component.Path)] =
                GraphRelationalProjection.Component(component, row);
        }
    }

    internal Expression NodeAdmission(
        GraphSourceDescriptor source,
        Expression row
    )
    {
        var result = _temporalAdmission?.Invoke(source, row) ?? Expression.Constant(true);

        if (_request.MembershipOnly)
        {
            return result;
        }

        var members = Members(source.Key!, row, "Key");
        AddGraphMembers(members, source, row);

        // WHY: Apply node predicates by index in their configured order while preserving the expression shape.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < _request.NodePredicates.Count; index++)
        {
            result = Expression.AndAlso(
                result,
                GraphRelationalProjection.ReferencePredicate(
                    _request.NodePredicates[index],
                    typeof(NodeReference<TGraphKey, TNodeKey>),
                    members));
        }

        return Expression.AndAlso(result, DataAdmission(source, row, _request.NodeDataPredicates));
    }

    internal Expression EdgeAdmission(
        GraphSourceDescriptor source,
        Expression row,
        Expression sourceKey,
        Expression targetKey,
        Expression edgeKey,
        Expression kind
    )
    {
        if (_request.EdgePredicates.Count == 0
            && _request.EdgeDataPredicates.Count == 0)
        {
            return _temporalAdmission?.Invoke(source, row) ?? Expression.Constant(true);
        }

        var admitted = Expression.Parameter(source.Metadata.ClrType, "admittedEdge");
        var predicate = EdgePredicate(
            source,
            admitted,
            GraphRelationalProjection.Replace(sourceKey, row, admitted),
            GraphRelationalProjection.Replace(targetKey, row, admitted),
            GraphRelationalProjection.Replace(edgeKey, row, admitted),
            GraphRelationalProjection.Replace(kind, row, admitted));

        predicate = Expression.AndAlso(SameLocator(source, row, admitted), predicate);

        // WHY: A boolean in EF's final Select can be evaluated in process. Putting
        // user admission in Any's predicate requires native WHERE translation instead.
        var native = GraphRelationalSourceQuery.Any(Root(source), Expression.Lambda(predicate, admitted));

        return Expression.AndAlso(native, _temporalAdmission?.Invoke(source, row) ?? Expression.Constant(true));
    }

    private Expression ServerNodeAdmission(
        GraphSourceDescriptor source,
        Expression row
    )
    {
        if (_temporalAdmission is null
            && (_request.MembershipOnly
                || (_request.NodePredicates.Count == 0 && _request.NodeDataPredicates.Count == 0)))
        {
            return Expression.Constant(true);
        }

        var admitted = Expression.Parameter(source.Metadata.ClrType, "admittedNode");
        var predicate = Expression.AndAlso(SameLocator(source, row, admitted), NodeAdmission(source, admitted));

        return GraphRelationalSourceQuery.Any(Root(source), Expression.Lambda(predicate, admitted));
    }

    private static Expression SameLocator(
        GraphSourceDescriptor source,
        Expression outer,
        Expression inner
    )
    {
        var locator = GraphRelationalSourceQuery.Locator(source);
        Expression predicate = Expression.Constant(true);

        // WHY: Build left-associated equality over aligned physical locator coordinates.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < locator.Count; index++)
        {
            predicate = Expression.AndAlso(
                predicate,
                GraphRelationalProjection.Equal(
                    GraphRelationalProjection.Property(outer, locator[index]),
                    GraphRelationalProjection.Property(inner, locator[index])));
        }

        return predicate;
    }

    private BinaryExpression EdgePredicate(
        GraphSourceDescriptor source,
        Expression row,
        Expression sourceKey,
        Expression targetKey,
        Expression edgeKey,
        Expression kind
    )
    {
        var members = new Dictionary<string, Expression>(StringComparer.Ordinal)
        {
            ["Source"] = sourceKey,
            ["Target"] = targetKey,
            ["Key"] = edgeKey,
            ["Kind"] = kind,
        };

        AddGraphMembers(members, source, row);

        if (!_request.Binding.Descriptor.IsMultigraph)
        {
            members["Key.First"] = sourceKey;
            members["Key.Second"] = targetKey;
            members["Key.Kind"] = kind;
        }

        AddCoordinates(source.SourceKey!, sourceKey, "Source", "Key.First");
        AddCoordinates(source.TargetKey!, targetKey, "Target", "Key.Second");

        Expression result = Expression.Constant(true);

        // WHY: Apply edge predicates by index in their configured order while preserving the expression shape.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < _request.EdgePredicates.Count; index++)
        {
            result = Expression.AndAlso(
                result,
                GraphRelationalProjection.ReferencePredicate(
                    _request.EdgePredicates[index],
                    typeof(EdgeReference<TGraphKey, TNodeKey, TEdgeKey>),
                    members));
        }

        return Expression.AndAlso(result, DataAdmission(source, row, _request.EdgeDataPredicates));

        void AddCoordinates(
            GraphKeyDescriptor key,
            Expression value,
            string prefix,
            string simplePrefix
        )
        {
            foreach (var component in key.Components.Where(component => component.Path.Count > 0))
            {
                var path = string.Join(".", component.Path);
                var scalar = GraphKeyExpressionShape.ReadComponent(value, component.Path);
                members[prefix + "." + path] = scalar;

                if (!_request.Binding.Descriptor.IsMultigraph)
                {
                    members[simplePrefix + "." + path] = scalar;
                }
            }
        }
    }

    /// <summary>Names real mapped dependencies without claiming native read-view qualification.</summary>
    internal IReadOnlyList<IEntityType> ConsumedEntities()
    {
        var entities = new HashSet<IEntityType>(ReferenceEqualityComparer.Instance);
        var visitor = new DependencyVisitor(_context.Model, entities);

        // WHY: Keep ordered index access to visit the selected source footprint in its stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _request.Binding.Descriptor.Sources.Count; index++)
        {
            var source = _request.Binding.Descriptor.Sources[index];

            if (source.Kind is not (GraphSourceKind.Instance
                or GraphSourceKind.Node
                or GraphSourceKind.HostNode
                or GraphSourceKind.Edge))
            {
                continue;
            }

            entities.Add(source.Metadata);

            // WHY: Keep ordered index access to visit the selected source footprint in its stored order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var roleIndex = 0; roleIndex < source.Roles.Count; roleIndex++)
            {
                var role = source.Roles[roleIndex];
                if (role.Kind is GraphRoleKind.SourceFilter)
                {
                    visitor.Visit(role.Expression);
                }
                else if (role.Kind is GraphRoleKind.EntityProjection
                    && (_request.NodeDataPredicates.Any(predicate => predicate.EntityType == role.ValueType)
                        || _request.EdgeDataPredicates.Any(predicate => predicate.EntityType == role.ValueType)))
                {
                    visitor.Visit(role.Expression);

                    if (role.NavigationName is { } name
                        && source.Metadata.FindNavigation(name) is { } navigation)
                    {
                        entities.Add(navigation.TargetEntityType);
                    }
                }
            }
        }

        // WHY: Keep ordered index access to visit the selected source footprint in its stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _request.NodePredicates.Count; index++)
        {
            visitor.Visit(_request.NodePredicates[index]);
        }

        // WHY: Keep ordered index access to visit the selected source footprint in its stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _request.EdgePredicates.Count; index++)
        {
            visitor.Visit(_request.EdgePredicates[index]);
        }

        // WHY: Keep ordered index access to visit the selected source footprint in its stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _request.NodeDataPredicates.Count; index++)
        {
            visitor.AddType(_request.NodeDataPredicates[index].EntityType);
            visitor.Visit(_request.NodeDataPredicates[index].Predicate);
        }

        // WHY: Keep ordered index access to visit the selected source footprint in its stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _request.EdgeDataPredicates.Count; index++)
        {
            visitor.AddType(_request.EdgeDataPredicates[index].EntityType);
            visitor.Visit(_request.EdgeDataPredicates[index].Predicate);
        }

        return entities.ToArray();
    }

    private Expression DataAdmission(
        GraphSourceDescriptor source,
        Expression row,
        IReadOnlyList<GraphTraversalDataPredicate> predicates
    )
    {
        Expression result = Expression.Constant(true);

        // WHY: Keep ordered index access to compose data predicates in their stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var predicateIndex = 0; predicateIndex < predicates.Count; predicateIndex++)
        {
            var predicate = predicates[predicateIndex];

            if (predicate.EntityType == source.Metadata.ClrType)
            {
                result = Expression.AndAlso(result, GraphRelationalProjection.Apply(predicate.Predicate, row));

                continue;
            }

            var projections = source
                .Roles
                .Where(role => role.Kind is GraphRoleKind.EntityProjection
                    && role.ValueType == predicate.EntityType
                    && role.Expression is not null)
                .ToArray();

            foreach (var projection in projections)
            {
                var navigation = projection.NavigationName is { } name
                    ? source.Metadata.FindNavigation(name)
                    : null;

                Expression condition;

                if (navigation is not null)
                {
                    var target = Expression.Parameter(navigation.TargetEntityType.ClrType, "data");
                    Expression related = Expression.Constant(true);

                    for (var component = 0; component < navigation.ForeignKey.Properties.Count; component++)
                    {
                        var dependent = navigation.IsOnDependent
                            ? row
                            : target;

                        var principal = navigation.IsOnDependent
                            ? target
                            : row;

                        related = Expression.AndAlso(
                            related,
                            GraphRelationalProjection.Equal(
                                GraphRelationalProjection.Property(
                                    dependent,
                                    navigation.ForeignKey.Properties[component]),
                                GraphRelationalProjection.Property(
                                    principal,
                                    navigation.ForeignKey.PrincipalKey.Properties[component])));
                    }

                    related = Expression.AndAlso(related, GraphRelationalProjection.Apply(predicate.Predicate, target));
                    condition = GraphRelationalSourceQuery.Any(
                        GraphRelationalSourceQuery.Root(
                            _context,
                            navigation.TargetEntityType),
                        Expression.Lambda(related, target));
                }
                else
                {
                    condition = GraphRelationalProjection.Apply(
                        predicate.Predicate,
                        GraphRelationalProjection.Apply(projection.Expression!, row));
                }

                var applicability = source.Roles.FirstOrDefault(role => role.Kind is GraphRoleKind.EntityProjection
                    && role.Name == projection.Name
                    && role.Flags.HasFlag(GraphRoleFlags.ConditionalProjection));

                if (applicability?.Expression is { } appliesTo)
                {
                    condition = Expression.OrElse(
                        Expression.Not(GraphRelationalProjection.Apply(appliesTo, row)),
                        condition);
                }

                result = Expression.AndAlso(result, condition);
            }
        }

        return result;
    }

    private static Dictionary<string, Expression> Members(
        GraphKeyDescriptor key,
        Expression row,
        string prefix
    )
    {
        var result = new Dictionary<string, Expression>(StringComparer.Ordinal)
        {
            [prefix] = GraphRelationalProjection.ReadKey(key, row),
        };

        for (var index = 0; index < key.CanonicalPaths.Count; index++)
        {
            var path = key.CanonicalPaths[index];

            if (path.Count > 0)
            {
                result[prefix + "." + string.Join(".", path)] =
                    GraphRelationalProjection.Component(key, index, row);
            }
        }

        return result;
    }

    private async ValueTask<bool> SameOriginalAsync(
        GraphSourceDescriptor first,
        IReadOnlyList<object?> firstKey,
        GraphSourceDescriptor second,
        IReadOnlyList<object?> secondKey,
        GraphRelationalReadSession session,
        CancellationToken cancellationToken
    )
    {
        if (GraphRelationalPhysicalIdentity.Correspondence(first, second) is null)
        {
            return false;
        }

        var firstRoot = GraphRelationalSourceQuery.Addresses(
            Root(first),
            GraphRelationalSourceQuery.Locator(first),
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            [new GraphRelationalCandidate(firstKey.ToArray())]);

        var secondRoot = GraphRelationalSourceQuery.Addresses(
            Root(second),
            GraphRelationalSourceQuery.Locator(second),
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            [new GraphRelationalCandidate(secondKey.ToArray())]);

        var left = Expression.Parameter(firstRoot.ElementType, "firstPrincipal");
        var right = Expression.Parameter(secondRoot.ElementType, "secondPrincipal");
        var same = GraphRelationalPhysicalIdentity.Same(first, left, second, right);
        var present = GraphRelationalSourceQuery.Any(secondRoot, Expression.Lambda(same, right));
        var query = GraphRelationalSourceQuery.Select<bool>(firstRoot, Expression.Lambda(present, left));
        var result = await query
            .AnyAsync(value => value, cancellationToken)
            .ConfigureAwait(false);

        session.Validate(session.Execution, cancellationToken);

        return result;
    }

    private sealed class DependencyVisitor : ExpressionVisitor
    {
        private readonly HashSet<IEntityType> _entities;
        private readonly IModel _model;

        public DependencyVisitor(
            IModel model,
            HashSet<IEntityType> entities
        )
        {
            _model = model;
            _entities = entities;
        }

        internal void AddType(
            Type clr
        )
        {
            foreach (var entity in _model.GetEntityTypes())
            {
                if (entity.ClrType == clr)
                {
                    _entities.Add(entity);
                }
            }
        }

        protected override Expression VisitExtension(
            Expression node
        )
        {
            if (node is EntityQueryRootExpression root)
            {
                _entities.Add(root.EntityType);

                return node;
            }

            return base.VisitExtension(node);
        }

        protected override Expression VisitMethodCall(
            MethodCallExpression node
        )
        {
            if (node.Method is { IsGenericMethod: true, Name: nameof(DbContext.Set) }
                && node.Method.DeclaringType == typeof(DbContext))
            {
                var clr = node
                    .Method
                    .GetGenericArguments()[0];

                var candidates = _model
                    .GetEntityTypes()
                    .Where(entity => entity.ClrType == clr)
                    .ToArray();

                if (node.Arguments is [ConstantExpression { Value: string name }])
                {
                    candidates = candidates
                        .Where(entity => entity.Name == name)
                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray();
                }

                if (candidates.Length != 1)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.QualificationUndetermined,
                        "A method-selected population has no unique mapped dependency.");
                }

                _entities.Add(candidates[0]);
            }

            return base.VisitMethodCall(node);
        }

        protected override Expression VisitMember(
            MemberExpression node
        )
        {
            if (node.Type.IsGenericType
                && node.Type.GetGenericTypeDefinition() == typeof(DbSet<>))
            {
                var clr = node
                    .Type
                    .GetGenericArguments()[0];

                var candidates = _model
                    .GetEntityTypes()
                    .Where(entity => entity.ClrType == clr)
                    .ToArray();

                if (candidates.Length != 1)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.QualificationUndetermined,
                        "A captured population has no unique mapped dependency.");
                }

                _entities.Add(candidates[0]);
            }

            return base.VisitMember(node);
        }
    }

    internal sealed record EndpointProjection(
        Expression Key,
        Expression Exists,
        Expression Admitted,
        Expression Claims
    );

    private sealed class NativeComponents : ExpressionVisitor
    {
        private readonly Expression _row;
        private readonly IReadOnlyDictionary<string, Expression> _values;

        public NativeComponents(
            Expression row,
            IReadOnlyDictionary<string, Expression> values
        )
        {
            _row = row;
            _values = values;
        }

        protected override Expression VisitMember(
            MemberExpression node
        ) => ReferenceEquals(node.Expression, _row) && _values.TryGetValue(node.Member.Name, out var value)
            ? value
            : base.VisitMember(node);

        protected override Expression VisitMethodCall(
            MethodCallExpression node
        ) => node.Method.DeclaringType == typeof(EF)
            && node.Method.Name == nameof(EF.Property)
            && ReferenceEquals(node.Arguments[0], _row)
            && node.Arguments[1] is ConstantExpression { Value: string name }
            && _values.TryGetValue(name, out var value)
                ? value
                : base.VisitMethodCall(node);
    }
}
