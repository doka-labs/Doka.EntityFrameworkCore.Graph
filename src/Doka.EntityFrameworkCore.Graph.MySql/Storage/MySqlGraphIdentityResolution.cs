namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>
/// Resolves native population identity before returning stable canonical keys to in-memory algorithms.
/// </summary>
internal sealed class MySqlGraphIdentityResolution<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly DbContext _context;
    private readonly GraphSourceDescriptor[] _instances;
    private readonly GraphSourceDescriptor[] _nodes;
    private readonly GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> _request;
    private Func<GraphSourceDescriptor, IQueryable>? _currentRoots;
    private Func<GraphSourceDescriptor, Expression, Expression>? _temporalAdmission;
    private Func<GraphSourceDescriptor, Expression, Expression, Expression, Expression>? _temporalPairAdmission;

    internal MySqlGraphIdentityResolution(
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

    /// <summary>Consumes actual prepared locking roots supplied by the same mutation owner.</summary>
    internal void UseCurrentRoots(
        Func<GraphSourceDescriptor, IQueryable> roots
    ) => _currentRoots = roots;

    internal void UseTemporalAdmission(
        Func<GraphSourceDescriptor, Expression, Expression> admission
    ) => _temporalAdmission = admission;

    /// <summary>Combines paired temporal membership without opening one TEMP relation twice.</summary>
    internal void UseTemporalPairAdmission(
        Func<GraphSourceDescriptor, Expression, Expression, Expression, Expression> admission
    ) => _temporalPairAdmission = admission;

    /// <summary>Projects both flags once while preserving all ordinary per-node traversal conditions.</summary>
    internal Expression? EndpointAdmissionMask(
        GraphSourceDescriptor source,
        Expression row
    )
    {
        if (_temporalPairAdmission is null)
        {
            return null;
        }

        var from = Endpoint(source.SourceKey!, row, false);
        var to = Endpoint(source.TargetKey!, row, false);

        return _temporalPairAdmission(source, row, from.Key, to.Key);
    }

    /// <summary>Checks the declared mapped graph population without introducing a fixed-instance registry.</summary>
    internal async ValueTask RequireGraphAsync(
        MySqlGraphSession session,
        CancellationToken cancellationToken
    )
    {
        if (_instances.Length == 0)
        {
            return;
        }

        foreach (var item in _instances)
        {
            var root = Root(item);
            var query = MySqlGraphSourceQuery.Select<bool>(
                root,
                Expression.Lambda(Expression.Constant(true), Expression.Parameter(root.ElementType, "instance")));

            var exists = await query
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false);

            session.Validate(cancellationToken);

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
        MySqlGraphSession session,
        CancellationToken cancellationToken
    )
    {
        MySqlGraphNodeRow<TNodeKey>? found = null;
        GraphSourceDescriptor? foundSource = null;
        var ownsFound = false;

        try
        {
            foreach (var source in _nodes)
            {
                var keyBinding = source.Key!;
                var row = Expression.Parameter(source.Metadata.ClrType, "node");
                var predicate = MySqlGraphProjection.EqualComponents(
                    keyBinding,
                    row,
                    MySqlGraphProjection.Split(keyBinding, key));

                var root = MySqlGraphSourceQuery.Where(Root(source), Expression.Lambda(predicate, row));
                var locator = MySqlGraphSourceQuery.Locator(source);
                var projection = Expression.New(
                    typeof(MySqlGraphNodeRow<TNodeKey>)
                        .GetConstructors()
                        .Single(),
                    MySqlGraphProjection.ReadKey(keyBinding, row),
                    ServerNodeAdmission(source, row),
                    MySqlGraphProjection.Locator(row, locator));

                var query = MySqlGraphSourceQuery.Select<MySqlGraphNodeRow<TNodeKey>>(
                    root,
                    Expression.Lambda(projection, row));

                using var rows = await MySqlGraphRows<MySqlGraphNodeRow<TNodeKey>>
                    .ReadAsync(
                        query,
                        session.Execution,
                        2,
                        cancellationToken)
                    .ConfigureAwait(false);

                session.Validate(cancellationToken);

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

                session.Validate(cancellationToken);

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
        ?? MySqlGraphSourceQuery.Root(_context, source, _request.Binding.GraphInstance);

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
            return MySqlGraphProjection.EqualComponents(
                endpoint,
                edge,
                MySqlGraphProjection.Split(endpoint, canonical));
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
            var match = MySqlGraphProjection.EqualComponents(
                key,
                node,
                MySqlGraphProjection.Split(key, canonical));

            for (var component = 0; component < endpoint.DependentForeignKey.Count; component++)
            {
                match = Expression.AndAlso(
                    match,
                    MySqlGraphProjection.Equal(
                        MySqlGraphProjection.Property(edge, endpoint.DependentForeignKey[component]),
                        MySqlGraphProjection.Property(node, endpoint.PrincipalKey[component])));
            }

            result = Expression.OrElse(
                result,
                MySqlGraphSourceQuery.Any(Root(source), Expression.Lambda(match, node)));
        }

        return result;
    }

    /// <summary>
    /// Builds endpoint membership, stored representation and admission as native correlated scalar projections.
    /// </summary>
    internal EndpointProjection Endpoint(
        GraphKeyDescriptor endpoint,
        Expression edge,
        bool includeTemporal = true,
        Func<GraphSourceDescriptor, bool>? includePopulation = null
    )
    {
        Expression exists = Expression.Constant(false);
        Expression admitted = Expression.Constant(false);

        // WHY: A canonical composite is not itself a mapped scalar. A captured,
        // inert default follows EF's parameter pipeline without invoking a key constructor.
        var key = MySqlGraphProjection.Parameter(default(TNodeKey), typeof(TNodeKey));
        Expression claims = Expression.Constant(0);

        for (var index = _nodes.Length - 1; index >= 0; index--)
        {
            var source = _nodes[index];

            if (includePopulation?.Invoke(source) is false)
            {
                continue;
            }

            if (endpoint.PrincipalSourcePath is { } selected
                && selected != source.Path)
            {
                continue;
            }

            var node = Expression.Parameter(source.Metadata.ClrType, "principal");
            var match = GraphRelationalEndpointMembership.Match(endpoint, source, edge, node);

            var root = MySqlGraphSourceQuery.Where(Root(source), Expression.Lambda(match, node));
            var present = MySqlGraphSourceQuery.Any(root);
            var nodeKey = source.Key!;
            var components = new Dictionary<string, Expression>(StringComparer.Ordinal);

            // WHY: Endpoint appends nodeKey.Properties entries directly in their existing traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var component = 0; component < nodeKey.Properties.Count; component++)
            {
                components.Add(
                    nodeKey.Properties[component].Name,
                    MySqlGraphSourceQuery.First(
                        root,
                        Expression.Lambda(
                            MySqlGraphProjection.Property(node, nodeKey.Properties[component]),
                            node)));
            }

            var nativeKey = new NativeComponents(node, components).Visit(
                MySqlGraphProjection.ReadKey(nodeKey, node));

            key = Expression.Condition(present, nativeKey, key);
            exists = Expression.OrElse(exists, present);
            admitted = Expression.OrElse(
                admitted,
                MySqlGraphSourceQuery.Any(
                    root,
                    Expression.Lambda(NodeAdmission(source, node, includeTemporal), node)));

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
            claims = MySqlGraphEndpointMembership.Bind(_nodes, endpoint, edge, Root)
                .Claims;
        }

        return new EndpointProjection(key, exists, admitted, claims);
    }

    /// <summary>Shares the source's actual native graph coordinates with result and admission predicates.</summary>
    internal Expression GraphReference(
        GraphSourceDescriptor source,
        Expression row
    ) => source.GraphKey is { } key
        ? MySqlGraphProjection.BoundGraphReference(_request.Binding.Graph, MySqlGraphProjection.ReadKey(key, row))
        : MySqlGraphProjection.Parameter(_request.Binding.Graph, typeof(GraphReference<TGraphKey>));

    private void AddGraphMembers(
        Dictionary<string, Expression> members,
        GraphSourceDescriptor source,
        Expression row
    )
    {
        members["Graph"] = GraphReference(source, row);
        members["Graph.Key"] = source.GraphKey is { } key
            ? MySqlGraphProjection.ReadKey(key, row)
            : MySqlGraphProjection.Parameter(_request.Binding.Graph.Key, typeof(TGraphKey));

        if (source.GraphKey is not { } scope)
        {
            return;
        }

        foreach (var component in scope.Components.Where(component => component.Path.Count != 0))
        {
            members["Graph.Key." + string.Join(".", component.Path)] = MySqlGraphProjection.Component(component, row);
        }
    }

    internal Expression NodeAdmission(
        GraphSourceDescriptor source,
        Expression row,
        bool includeTemporal = true
    )
    {
        var result = includeTemporal
            ? _temporalAdmission?.Invoke(source, row) ?? Expression.Constant(true)
            : Expression.Constant(true);

        if (_request.MembershipOnly)
        {
            return result;
        }

        var members = Members(source.Key!, row, "Key");
        AddGraphMembers(members, source, row);

        // WHY: NodeAdmission folds _request.NodePredicates operands into the native expression tree in their current
        // order.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < _request.NodePredicates.Count; index++)
        {
            result = Expression.AndAlso(
                result,
                MySqlGraphProjection.ReferencePredicate(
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
            MySqlGraphProjection.Replace(sourceKey, row, admitted),
            MySqlGraphProjection.Replace(targetKey, row, admitted),
            MySqlGraphProjection.Replace(edgeKey, row, admitted),
            MySqlGraphProjection.Replace(kind, row, admitted));

        predicate = Expression.AndAlso(SameLocator(source, row, admitted), predicate);

        // WHY: A boolean in EF's final Select can be evaluated in process. Putting
        // user admission in Any's predicate requires native WHERE translation instead.
        var native = MySqlGraphSourceQuery.Any(Root(source), Expression.Lambda(predicate, admitted));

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

        return MySqlGraphSourceQuery.Any(Root(source), Expression.Lambda(predicate, admitted));
    }

    private static Expression SameLocator(
        GraphSourceDescriptor source,
        Expression outer,
        Expression inner
    )
    {
        var locator = MySqlGraphSourceQuery.Locator(source);
        Expression predicate = Expression.Constant(true);

        // WHY: SameLocator folds locator operands into the native expression tree in their current order.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < locator.Count; index++)
        {
            predicate = Expression.AndAlso(
                predicate,
                MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Property(outer, locator[index]),
                    MySqlGraphProjection.Property(inner, locator[index])));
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

        // WHY: EdgePredicate folds _request.EdgePredicates operands into the native expression tree in their current
        // order.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < _request.EdgePredicates.Count; index++)
        {
            result = Expression.AndAlso(
                result,
                MySqlGraphProjection.ReferencePredicate(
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

    internal IReadOnlyList<IEntityType> ConsumedEntities()
    {
        var visitor = new MySqlGraphSourceDependencies(_context.Model);

        // WHY: ConsumedEntities appends _request.Binding.Descriptor.Sources entries directly in their existing
        // traversal order.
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

            visitor.Add(source.Metadata);

            // WHY: Visit source.Roles in captured order while collecting the actual query dependencies.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var roleIndex = 0; roleIndex < source.Roles.Count; roleIndex++)
            {
                var role = source.Roles[roleIndex];

                if (role.Kind is GraphRoleKind.SourceFilter
                    && role.Expression is { } filter)
                {
                    visitor.Visit(filter);
                }
            }
        }

        foreach (var predicate in _request.NodeDataPredicates.Concat(_request.EdgeDataPredicates))
        {
            visitor.AddType(predicate.EntityType);
            visitor.Visit(predicate.Predicate);
        }

        return visitor.Entities;
    }

    private Expression DataAdmission(
        GraphSourceDescriptor source,
        Expression row,
        IReadOnlyList<GraphTraversalDataPredicate> predicates
    )
    {
        Expression result = Expression.Constant(true);

        // WHY: DataAdmission folds predicates operands into the native expression tree in their current order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var predicateIndex = 0; predicateIndex < predicates.Count; predicateIndex++)
        {
            var predicate = predicates[predicateIndex];

            if (predicate.EntityType == source.Metadata.ClrType)
            {
                result = Expression.AndAlso(result, MySqlGraphProjection.Apply(predicate.Predicate, row));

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
                            MySqlGraphProjection.Equal(
                                MySqlGraphProjection.Property(dependent, navigation.ForeignKey.Properties[component]),
                                MySqlGraphProjection.Property(
                                    principal,
                                    navigation.ForeignKey.PrincipalKey.Properties[component])));
                    }

                    related = Expression.AndAlso(related, MySqlGraphProjection.Apply(predicate.Predicate, target));
                    condition = MySqlGraphSourceQuery.Any(
                        MySqlGraphSourceQuery.Root(
                            _context,
                            navigation.TargetEntityType),
                        Expression.Lambda(related, target));
                }
                else
                {
                    condition = MySqlGraphProjection.Apply(
                        predicate.Predicate,
                        MySqlGraphProjection.Apply(projection.Expression!, row));
                }

                var applicability = source.Roles.FirstOrDefault(role => role.Kind is GraphRoleKind.EntityProjection
                    && role.Name == projection.Name
                    && role.Flags.HasFlag(GraphRoleFlags.ConditionalProjection));

                if (applicability?.Expression is { } appliesTo)
                {
                    condition = Expression.OrElse(
                        Expression.Not(MySqlGraphProjection.Apply(appliesTo, row)),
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
            [prefix] = MySqlGraphProjection.ReadKey(key, row),
        };

        for (var index = 0; index < key.CanonicalPaths.Count; index++)
        {
            var path = key.CanonicalPaths[index];

            if (path.Count > 0)
            {
                result[prefix + "." + string.Join(".", path)] =
                    MySqlGraphProjection.Component(key, index, row);
            }
        }

        return result;
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private async ValueTask<bool> SameOriginalAsync(
        GraphSourceDescriptor first,
        IReadOnlyList<object?> firstKey,
        GraphSourceDescriptor second,
        IReadOnlyList<object?> secondKey,
        MySqlGraphSession session,
        CancellationToken cancellationToken
    )
    {
        if (MySqlGraphPhysicalIdentity.Correspondence(first, second) is null)
        {
            return false;
        }

        var firstRoot = MySqlGraphSourceQuery.Addresses(
            Root(first),
            MySqlGraphSourceQuery.Locator(first),

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            [new MySqlGraphCandidate(firstKey.ToArray())]);

        var secondRoot = MySqlGraphSourceQuery.Addresses(
            Root(second),
            MySqlGraphSourceQuery.Locator(second),

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            [new MySqlGraphCandidate(secondKey.ToArray())]);

        var left = Expression.Parameter(firstRoot.ElementType, "firstPrincipal");
        var right = Expression.Parameter(secondRoot.ElementType, "secondPrincipal");
        var same = MySqlGraphPhysicalIdentity.Same(first, left, second, right);
        var present = MySqlGraphSourceQuery.Any(secondRoot, Expression.Lambda(same, right));
        var query = MySqlGraphSourceQuery.Select<bool>(firstRoot, Expression.Lambda(present, left));
        var result = await query
            .AnyAsync(value => value, cancellationToken)
            .ConfigureAwait(false);

        session.Validate(cancellationToken);

        return result;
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
