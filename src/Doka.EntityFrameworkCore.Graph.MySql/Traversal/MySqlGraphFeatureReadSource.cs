namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Projects explicit feature roles from the actual initialized structural read session.</summary>
internal sealed class MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>
    : IGraphFeatureReadSource<TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> _request;
    private readonly MySqlGraphSession _session;
    private readonly MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;

    internal MySqlGraphFeatureReadSource(
        GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        MySqlGraphSession session
    )
    {
        _request = request;
        _source = source;
        _session = session;
    }

    IGraphFeatureCursor<TNodeKey> IGraphFeatureReadSource<TNodeKey>.Open(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphRoleDescriptor> roles
    ) => Open(source, roles);

    IGraphFeatureCursor<TNodeKey> IGraphFeatureReadSource<TNodeKey>.OpenOwned(
        GraphSourceDescriptor source,
        IGraphFeaturePage<TNodeKey> parents,
        IReadOnlyList<GraphRoleDescriptor> roles
    ) => OpenOwned(source, RequirePage(parents), roles);

    IGraphFeatureCursor<TNodeKey> IGraphFeatureReadSource<TNodeKey>.OpenOwnedRecurrences(
        GraphSourceDescriptor source,
        IGraphFeaturePage<TNodeKey> parents
    ) => OpenOwnedRecurrences(source, RequirePage(parents));

    IGraphFeatureCursor<TNodeKey> IGraphFeatureReadSource<TNodeKey>.OpenNode(
        TNodeKey key,
        GraphSourceDescriptor source,
        IReadOnlyList<GraphRoleDescriptor> roles
    ) => OpenNode(key, source, roles);

    IGraphFeatureCursor<TNodeKey> IGraphFeatureReadSource<TNodeKey>.OpenTargets(
        IGraphFeaturePage<TNodeKey> edges,
        GraphSourceDescriptor nodes,
        IReadOnlyList<GraphRoleDescriptor> roles,
        TNodeKey current,
        GraphTraversalDirection direction
    ) => OpenTargets(RequirePage(edges), nodes, roles, current, direction);

    /// <summary>Reads every participating original of one actual source in bounded native pages.</summary>
    internal Cursor Open(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphRoleDescriptor> roles
    )
    {
        RequireSource(source, roles);

        if (GraphSourceScope.IsAuxiliary(source.Kind))
        {
            throw Invalid("An auxiliary feature read requires its bounded actual owner page.");
        }

        var root = _source.Identity.Root(source);
        var row = Expression.Parameter(root.ElementType, "featureOriginal");

        return new Cursor(
            this,
            source,
            roles,
            root,
            row,
            row,
            Expression.Constant(-1),
            null);
    }

    /// <summary>Selects one node operand through its complete actual native canonical binding.</summary>
    internal Cursor OpenNode(
        TNodeKey key,
        GraphSourceDescriptor nodes,
        IReadOnlyList<GraphRoleDescriptor> roles
    )
    {
        RequireSource(nodes, roles);

        if (nodes.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
        {
            throw Invalid("A node feature operand requires an actual node source.");
        }

        var row = Expression.Parameter(nodes.Metadata.ClrType, "featureNodeOperand");
        var predicate = _source.Identity.Matches(nodes.Key!, row, key);
        var root = MySqlGraphSourceQuery.Where(_source.Identity.Root(nodes), Expression.Lambda(predicate, row));

        return new Cursor(
            this,
            nodes,
            roles,
            root,
            row,
            row,
            Expression.Constant(-1),
            null);
    }

    /// <summary>Reads declared children for all rows of one actual parent page in one native relation.</summary>
    internal Cursor OpenOwned(
        GraphSourceDescriptor child,
        Page parents,
        IReadOnlyList<GraphRoleDescriptor> roles
    )
    {
        RequireSource(child, roles);

        return Owned(child, parents, roles);
    }

    /// <summary>Projects an actual recurrence and its shared native clear-assignment test for bounded owners.</summary>
    internal Cursor OpenOwnedRecurrences(
        GraphSourceDescriptor child,
        Page parents
    )
    {
        RequireSource(child, []);

        if (child.Kind is not GraphSourceKind.Recurrence)
        {
            throw Invalid("A recurrence feature read requires its actual recurrence source.");
        }

        var read = child.Roles.Single(role => role.Kind is GraphRoleKind.RecurrenceRead);

        return Owned(child, parents, [read, GraphRelationalFeatureDecoding.RecurrenceClearTest(child)]);
    }

    private static Page RequirePage(
        IGraphFeaturePage<TNodeKey> page
    ) => page as Page
        ?? throw Invalid("A feature child requires its actual native parent page owner.");

    private Cursor Owned(
        GraphSourceDescriptor child,
        Page parents,
        IReadOnlyList<GraphRoleDescriptor> roles
    )
    {
        parents.RequireCurrent(this);
        var chain = GraphSourceScope.Resolve(_request.Binding.Descriptor, child);

        if (chain.Count < 2
            || !ReferenceEquals(chain[1], parents.Source))
        {
            throw Invalid("A feature child requires its exact declared parent page.");
        }

        return Join(child, parents, roles, (owner, feature) => OwnerMatch(child, feature, parents, owner));
    }

    /// <summary>Reads actual target-node facts for every original edge occurrence in a bounded page.</summary>
    internal Cursor OpenTargets(
        Page edges,
        GraphSourceDescriptor nodes,
        IReadOnlyList<GraphRoleDescriptor> roles,
        TNodeKey current,
        GraphTraversalDirection direction
    )
    {
        RequireSource(nodes, roles);
        edges.RequireCurrent(this);

        if (edges.Source.Kind is not GraphSourceKind.Edge
            || nodes.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
        {
            throw Invalid("Target feature reads require original edge and node sources.");
        }

        return Join(
            nodes,
            edges,
            roles,
            (edge, node) =>
            {
                var kind = MySqlGraphProjection.EdgeKind(edges.Source, edge, _request.Binding.Descriptor.Kind);
                Expression reversed = direction is GraphTraversalDirection.Reverse
                    ? Expression.Equal(kind, Expression.Constant(EdgeKind.Directed))
                    : Expression.Constant(false);

                var opposite = Expression.AndAlso(
                    Expression.Equal(kind, Expression.Constant(EdgeKind.Undirected)),
                    Expression.Not(_source.Identity.Matches(edges.Source.SourceKey!, edge, current)));

                reversed = Expression.OrElse(reversed, opposite);
                var principal = Expression.Parameter(nodes.Metadata.ClrType, "targetPrincipal");
                var from = Match(edges.Source.SourceKey!);
                var to = Match(edges.Source.TargetKey!);

                return Expression.Condition(reversed, from, to);

                Expression Match(
                    GraphKeyDescriptor endpoint
                ) => endpoint.PrincipalSourcePath is { } path
                    && !StringComparer.Ordinal.Equals(path, nodes.Path)
                        ? Expression.Constant(false)
                        : MySqlGraphProjection.Replace(
                            MySqlGraphEndpointMembership.Match(endpoint, nodes, edge, principal),
                            principal,
                            node);
            });
    }

    /// <summary>Projects the exact already charged original edge candidates without rescanning incidents.</summary>
    internal async ValueTask<Page> ProjectEdgesAsync(
        GraphSourceDescriptor source,
        IReadOnlyList<MySqlGraphCandidate> candidates,
        IReadOnlyList<GraphRoleDescriptor> roles,
        CancellationToken cancellationToken
    )
    {
        RequireSource(source, roles);
        await QualifyAsync(source, roles, cancellationToken)
            .ConfigureAwait(false);

        var row = Expression.Parameter(source.Metadata.ClrType, "featureEdge");
        var root = _source.Identity.Root(source);

        return await ProjectAsync(
                source,
                roles,
                root,
                row,
                row,
                Expression.Constant(-1),
                candidates,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private Cursor Join(
        GraphSourceDescriptor child,
        Page parents,
        IReadOnlyList<GraphRoleDescriptor> roles,
        Func<Expression, Expression, Expression> match
    )
    {
        var parent = Expression.Parameter(parents.Query.ElementType, "featureParent");
        var childRoot = _source.Identity.Root(child);
        var childRow = Expression.Parameter(childRoot.ElementType, "ownedFeature");
        var predicate = match(parents.Row(parent), childRow);
        var selected = MySqlGraphSourceQuery.Where(childRoot, Expression.Lambda(predicate, childRow));
        var pairType = typeof(MySqlGraphFeaturePair<,>).MakeGenericType(parent.Type, childRow.Type);
        var constructor = pairType
            .GetConstructors()
            .Single();

        var collectionType = typeof(Func<,>).MakeGenericType(
            parent.Type,
            typeof(IEnumerable<>).MakeGenericType(childRow.Type));

        var collection = Expression.Lambda(collectionType, selected.Expression, parent);

        // WHY: EF rebinds member access through a transparent projection using NewExpression.Members.
        // A constructor without member correspondence leaves EF.Property pointed at a client wrapper.
        var result = Expression.Lambda(
            Expression.New(
                constructor,
                [parent, childRow],
                pairType.GetProperty(nameof(MySqlGraphFeaturePair<object, object>.Parent))!,
                pairType.GetProperty(nameof(MySqlGraphFeaturePair<object, object>.Child))!),
            parent,
            childRow);

        var method = typeof(Queryable)
            .GetMethods()
            .Single(candidate => candidate.Name == nameof(Queryable.SelectMany)
                && candidate.GetParameters()
                    .Length
                == 3
                && candidate.GetGenericArguments()
                    .Length
                == 3
                && candidate
                    .GetParameters()[1]
                    .ParameterType
                    .GetGenericArguments()[0]
                    .GetGenericArguments()
                    .Length
                == 2);

        var query = parents.Query.Provider.CreateQuery(
            Expression.Call(
                method.MakeGenericMethod(
                    parent.Type,
                    childRow.Type,
                    pairType),
                parents.Query.Expression,
                Expression.Quote(collection),
                Expression.Quote(result)));

        var pair = Expression.Parameter(pairType, "ownedFeaturePair");
        var actual = Expression.Property(pair, nameof(MySqlGraphFeaturePair<object, object>.Child));
        var owner = Expression.Property(pair, nameof(MySqlGraphFeaturePair<object, object>.Parent));
        var ownerOrdinal = parents.Ordinal(owner);

        return new Cursor(
            this,
            child,
            roles,
            query,
            pair,
            actual,
            ownerOrdinal,
            parents);
    }

    private Expression OwnerMatch(
        GraphSourceDescriptor child,
        Expression feature,
        Page parents,
        Expression owner
    )
    {
        var role = GraphSourceScope.OwnerRole(child);
        var key = role.KeyBinding!;
        Expression match;

        if (parents.Source.Kind is GraphSourceKind.Edge
            && !_request.Binding.Descriptor.IsMultigraph
            && key.Components is [{ Path.Count: 0 }])
        {
            // WHY: An opaque converted simple key has no SQL inverse. Bind all actual projected
            // parent witnesses in one bounded native predicate through that child's own converter.
            match = Expression.Constant(false);
            var ownerOrdinal = parents.OrdinalForOriginal(owner);

            for (var index = 0; index < parents.Count; index++)
            {
                var identity = parents.Rows[index].Key
                    ?? throw Invalid("An original simple owner has no actual canonical identity.");

                var owned = MySqlGraphProjection.EqualComponents(
                    key,
                    feature,
                    MySqlGraphProjection.Split(key, identity));

                var parts = MySqlGraphCanonicalIdentity.ReadSimpleKey(identity);

                if (parts.Kind is EdgeKind.Undirected)
                {
                    var reverse = MySqlGraphCanonicalIdentity.CreateSimpleKey(
                        key.CanonicalType,
                        parts.Second,
                        parts.First,
                        parts.Kind);

                    owned = Expression.OrElse(
                        owned,
                        MySqlGraphProjection.EqualComponents(
                            key,
                            feature,
                            MySqlGraphProjection.Split(key, reverse)));
                }

                match = Expression.OrElse(
                    match,
                    Expression.AndAlso(
                        Expression.Equal(ownerOrdinal, Expression.Constant(index)),
                        owned));
            }
        }
        else
        {
            match = MySqlGraphCanonicalIdentity.FeatureOwner(
                _request.Binding.Descriptor,
                parents.Source,
                owner,
                role,
                feature,
                _source.Identity.Root);
        }

        if (child.GraphKey is { } childScope
            && parents.Source.GraphKey is { } parentScope)
        {
            match = Expression.AndAlso(
                match,
                MySqlGraphCanonicalIdentity.Equal(
                    childScope,
                    feature,
                    parentScope,
                    owner));
        }

        return match;
    }

    private void RequireSource(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphRoleDescriptor> roles
    )
    {
        _session.Validate(CancellationToken.None);

        if (!_request.Binding.Descriptor.Sources.Any(value => ReferenceEquals(value, source))
            || roles.Any(role => !source.Roles.Any(value => ReferenceEquals(value, role))))
        {
            throw Invalid("Feature reads require actual sources and roles of the bound graph definition.");
        }
    }

    private async ValueTask QualifyAsync(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphRoleDescriptor> roles,
        CancellationToken cancellationToken
    )
    {
        var closure = GraphSourceScope.RequiredSources(_request.Binding.Descriptor, source);
        var dependencies = new MySqlGraphSourceDependencies(_session.Context.Model);

        // WHY: Discover source dependencies in the definition's captured closure order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < closure.Count; sourceIndex++)
        {
            var selected = closure[sourceIndex];

            var entities = MySqlGraphSourceDependencies.CollectSource(selected);

            // WHY: Add the captured source-entity dependencies before visiting the requested feature-role expressions.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var entityIndex = 0; entityIndex < entities.Count; entityIndex++)
            {
                var entity = entities[entityIndex];

                dependencies.Add(entity);
            }
        }

        // WHY: Visit each requested role expression after collecting the actual source dependencies.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var roleIndex = 0; roleIndex < roles.Count; roleIndex++)
        {
            var role = roles[roleIndex];

            dependencies.Visit(role.Expression);
        }

        await _session
            .RuntimeFacts
            .EnsureTransactionalAsync(_session, dependencies.Entities, cancellationToken)
            .ConfigureAwait(false);
    }

    private async ValueTask<Page> ProjectAsync(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphRoleDescriptor> roles,
        IQueryable root,
        ParameterExpression parameter,
        Expression row,
        Expression ownerOrdinal,
        IReadOnlyList<MySqlGraphCandidate> candidates,
        CancellationToken cancellationToken,
        Page? parents = null
    )
    {
        var locator = MySqlGraphSourceQuery.Locator(source);
        var query = SelectAddresses(root, parameter, row, ownerOrdinal, locator, candidates);
        var ordinal = Ordinal(parameter, row, ownerOrdinal, locator, candidates);
        var shaping = new MySqlGraphSourceQuery.ScalarProjection(
            ordinal,
            _session.Context.GetService<ITypeMappingSource>());

        var values = new Expression[roles.Count];

        for (var index = 0; index < roles.Count; index++)
        {
            values[index] = Expression.Convert(
                shaping.Shape(GraphRelationalFeatureProjection.Read(roles[index], row)),
                typeof(object));
        }

        var facts = EdgeFacts(source, row);
        var key = Key(source, row);
        var body = Expression.New(
            typeof(GraphRelationalFeatureRow<TNodeKey>)
                .GetConstructors()
                .Single(),
            ordinal,
            ownerOrdinal,
            Expression.NewArrayInit(typeof(object), values),
            Expression.Convert(shaping.Shape(key), typeof(object)),
            facts,
            MySqlGraphProjection.Locator(row, locator));

        var selected = MySqlGraphSourceQuery.Select<GraphRelationalFeatureRow<TNodeKey>>(
            query,
            Expression.Lambda(body, parameter));

        using var reservation = new CandidateReservation(_session.Execution, checked(candidates.Count + 1));

        if (_session.Execution.RemainingRetainedRecords is { } remaining
            && remaining < candidates.Count + 2L)
        {
            throw _session.Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
        }

        var rows = await MySqlGraphRows<GraphRelationalFeatureRow<TNodeKey>>
            .ReadAsync(
                selected,
                _session.Execution,
                checked(candidates.Count + 1),
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            _session.Validate(cancellationToken);

            if (rows is null
                || rows.Count != candidates.Count)
            {
                throw Changed();
            }

            for (var index = 0; index < rows.Count; index++)
            {
                if (rows[index].Ordinal != index)
                {
                    throw Changed();
                }
            }

            var page = new Page(
                this,
                source,
                query,
                parameter,
                row,
                ownerOrdinal,
                candidates.ToArray(),
                rows,
                parents);

            reservation.Transfer();

            return page;
        }
        catch
        {
            rows?.Dispose();

            throw;
        }
    }

    private Expression Key(
        GraphSourceDescriptor source,
        Expression row
    )
    {
        if (source.Kind is GraphSourceKind.Edge
            && !_request.Binding.Descriptor.IsMultigraph)
        {
            var from = _source.Identity.Endpoint(source.SourceKey!, row);
            var to = _source.Identity.Endpoint(source.TargetKey!, row);
            var kind = MySqlGraphProjection.EdgeKind(source, row, _request.Binding.Descriptor.Kind);
            var validKind = Expression.OrElse(
                Expression.Equal(kind, Expression.Constant(EdgeKind.Directed)),
                Expression.Equal(kind, Expression.Constant(EdgeKind.Undirected)));

            return Expression.Condition(
                Expression.AndAlso(Expression.AndAlso(from.Exists, to.Exists), validKind),
                Expression.Convert(
                    Expression.New(
                        typeof(SimpleEdgeKey<TNodeKey>)
                            .GetConstructors()
                            .Single(),
                        from.Key,
                        to.Key,
                        kind),
                    typeof(object)),
                Expression.Constant(null, typeof(object)));
        }

        var key = MySqlGraphCanonicalIdentity.ParentKey(source);

        return key is null
            ? Expression.Constant(null, typeof(object))
            : MySqlGraphProjection.ReadKey(key, row);
    }

    private Expression EdgeFacts(
        GraphSourceDescriptor source,
        Expression row
    )
    {
        if (source.Kind is not GraphSourceKind.Edge)
        {
            return Expression.Constant(null, typeof(MySqlGraphEdgeRow<TNodeKey>));
        }

        var from = _source.Identity.Endpoint(source.SourceKey!, row);
        var to = _source.Identity.Endpoint(source.TargetKey!, row);
        var kind = MySqlGraphProjection.EdgeKind(source, row, _request.Binding.Descriptor.Kind);
        var key = _request.Binding.Descriptor.IsMultigraph
            ? MySqlGraphProjection.ReadKey(source.Key!, row)
            : Expression.New(
                typeof(SimpleEdgeKey<TNodeKey>)
                    .GetConstructors()
                    .Single(),
                from.Key,
                to.Key,
                kind);

        var admission = _source.Identity.EdgeAdmission(source, row, from.Key, to.Key, key, kind);

        return MySqlGraphEdgeRowProjection<TGraphKey, TNodeKey, TEdgeKey>.Build(
            false,
            from,
            to,
            key,
            kind,
            admission,
            _source.Identity.EndpointAdmissionMask(source, row));
    }

    private static IQueryable SelectAddresses(
        IQueryable root,
        ParameterExpression parameter,
        Expression row,
        Expression ownerOrdinal,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<MySqlGraphCandidate> candidates
    )
    {
        Expression match = Expression.Constant(false);

        // WHY: Fold supplied candidate addresses left to right into the existing server-side OR expression.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var candidateIndex = 0; candidateIndex < candidates.Count; candidateIndex++)
        {
            var candidate = candidates[candidateIndex];

            match = Expression.OrElse(match, Address(row, ownerOrdinal, locator, candidate));
        }

        var selected = MySqlGraphSourceQuery.Where(root, Expression.Lambda(match, parameter));

        return Ordered(selected, parameter, row, ownerOrdinal, locator);
    }

    private static IQueryable Ordered(
        IQueryable root,
        ParameterExpression parameter,
        Expression row,
        Expression ownerOrdinal,
        IReadOnlyList<IProperty> locator
    )
    {
        var ordered = ownerOrdinal is not ConstantExpression;
        var selected = ordered
            ? MySqlGraphSourceQuery.Ordered(root, Expression.Lambda(ownerOrdinal, parameter))
            : root;

        // WHY: Append locator ordering in physical key order, retaining the first OrderBy and subsequent ThenBy calls.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var propertyIndex = 0; propertyIndex < locator.Count; propertyIndex++)
        {
            var property = locator[propertyIndex];

            var value = MySqlGraphProjection.Property(row, property);
            selected = selected.Provider.CreateQuery(
                Expression.Call(
                    typeof(Queryable),
                    ordered
                        ? nameof(Queryable.ThenBy)
                        : nameof(Queryable.OrderBy),
                    [selected.ElementType, value.Type],
                    selected.Expression,
                    Expression.Quote(
                        Expression.Lambda(
                            value,
                            parameter))));

            ordered = true;
        }

        return selected;
    }

    private static Expression Address(
        Expression row,
        Expression ownerOrdinal,
        IReadOnlyList<IProperty> locator,
        MySqlGraphCandidate candidate
    )
    {
        var address = MySqlGraphSourceQuery.Address(row, locator, candidate);

        return candidate.Locator.Length == locator.Count
            ? address
            : Expression.AndAlso(
                address,
                Expression.Equal(ownerOrdinal, Expression.Constant((int)candidate.Locator[locator.Count]!)));
    }

    private static Expression Ordinal(
        ParameterExpression parameter,
        Expression row,
        Expression ownerOrdinal,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<MySqlGraphCandidate> candidates
    )
    {
        Expression ordinal = Expression.Constant(-1);

        for (var index = candidates.Count - 1; index >= 0; index--)
        {
            ordinal = Expression.Condition(
                Address(row, ownerOrdinal, locator, candidates[index]),
                Expression.Constant(index),
                ordinal);
        }

        return ordinal;
    }

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.InvalidRequest, message);

    private static GraphQueryException Changed() => new(
        GraphQueryFailureReason.SessionChanged,
        "The bounded feature relation lost its actual complete native page correspondence.");

    /// <summary>Owns one selected original page and its exact native row correspondence.</summary>
    internal sealed class Page : IGraphFeaturePage<TNodeKey>
    {
        private readonly MySqlGraphCandidate[] _candidates;
        private readonly Expression _ordinal;
        private readonly bool _original;
        private readonly MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey> _owner;
        private readonly ParameterExpression _parameter;
        private readonly Page? _parents;
        private readonly Expression _row;
        private MySqlGraphRows<GraphRelationalFeatureRow<TNodeKey>>? _rows;

        internal Page(
            MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey> owner,
            GraphSourceDescriptor source,
            IQueryable query,
            ParameterExpression parameter,
            Expression row,
            Expression ownerOrdinal,
            MySqlGraphCandidate[] candidates,
            MySqlGraphRows<GraphRelationalFeatureRow<TNodeKey>> rows,
            Page? parents
        )
        {
            _owner = owner;
            Source = source;
            _candidates = candidates;
            _rows = rows;
            _parents = parents;
            _original = ReferenceEquals(parameter, row);
            Query = query;
            _parameter = parameter;
            _row = row;
            _ordinal = MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>.Ordinal(
                parameter,
                row,
                ownerOrdinal,
                MySqlGraphSourceQuery.Locator(source),
                candidates);
        }

        internal IQueryable Query { get; }
        internal bool IsDisposed => _rows is null;

        public GraphSourceDescriptor Source { get; }
        public int Count => Rows.Count;

        public IReadOnlyList<GraphRelationalFeatureRow<TNodeKey>> Rows => (_rows
            ?? throw new ObjectDisposedException(nameof(Page))).Rows;

        public void Dispose()
        {
            if (_rows is not { } rows)
            {
                return;
            }

            _rows = null;
            var failure = GraphReadCleanup.Capture(rows, null);
            failure = GraphReadCleanup.Release(_owner._session.Execution, _candidates.Length + 1L, failure);
            Array.Clear(_candidates);
            GraphReadCleanup.Throw(failure);
        }

        internal Expression Row(
            Expression parameter
        ) => MySqlGraphProjection.Replace(_row, _parameter, parameter);

        internal Expression Ordinal(
            Expression parameter
        )
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            _parents?.RequireCurrent(_owner);

            return MySqlGraphProjection.Replace(_ordinal, _parameter, parameter);
        }

        internal Expression OrdinalForOriginal(
            Expression row
        )
        {
            if (!_original)
            {
                throw Invalid("An opaque structural owner requires its actual original source page.");
            }

            return MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>.Ordinal(
                Expression.Parameter(row.Type, "originalOwner"),
                row,
                Expression.Constant(-1),
                MySqlGraphSourceQuery.Locator(Source),
                _candidates);
        }

        internal void RequireCurrent(
            MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey> owner
        )
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            _parents?.RequireCurrent(owner);

            if (!ReferenceEquals(_owner._session, owner._session))
            {
                throw Invalid("Feature pages cannot cross their actual native read session.");
            }
        }
    }

    /// <summary>Pages one actual source relation, including a bounded multi-owner native child join.</summary>
    internal sealed class Cursor : IGraphFeatureCursor<TNodeKey>
    {
        private readonly MySqlGraphAddressQuery? _address;
        private readonly MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey> _owner;
        private readonly Expression _ownerOrdinal;
        private readonly ParameterExpression _parameter;
        private readonly Page? _parents;
        private readonly IReadOnlyList<GraphRoleDescriptor> _roles;
        private readonly IQueryable _root;
        private readonly Expression _row;
        private readonly GraphSourceDescriptor _source;
        private bool _disposed;
        private int _offset;

        internal Cursor(
            MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey> owner,
            GraphSourceDescriptor source,
            IReadOnlyList<GraphRoleDescriptor> roles,
            IQueryable root,
            ParameterExpression parameter,
            Expression row,
            Expression ownerOrdinal,
            Page? parents
        )
        {
            _owner = owner;
            _source = source;
            _roles = roles;
            _root = root;
            _parameter = parameter;
            _row = row;
            _ownerOrdinal = ownerOrdinal;
            _parents = parents;
            owner._session.Execution.Retain(1);

            try
            {
                _address = parents is null
                    ? MySqlGraphAddressQuery.Bind(owner._session, source)
                    : null;
            }
            catch
            {
                owner._session.Execution.Release(1);

                throw;
            }
        }

        async ValueTask<IGraphFeaturePage<TNodeKey>?> IGraphFeatureCursor<TNodeKey>.ReadAsync(
            int maximum,
            CancellationToken cancellationToken
        ) => await ReadAsync(maximum, cancellationToken)
            .ConfigureAwait(false);

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            try
            {
                _address?.Dispose();
            }
            finally
            {
                _owner._session.Execution.Release(1);
            }
        }

        /// <summary>Reads one bounded page; its parent page must remain owned while this cursor is used.</summary>
        internal async ValueTask<Page?> ReadAsync(
            int maximum,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
            _parents?.RequireCurrent(_owner);
            var session = _owner._session;
            session.Validate(cancellationToken);
            await _owner
                .QualifyAsync(_source, _roles, cancellationToken)
                .ConfigureAwait(false);

            var root = _address is null
                ? _root
                : _address.Direct(_root);

            var locator = MySqlGraphSourceQuery.Locator(_source);

            // WHY: Ordering is shared with the final projection; candidate selection has no address filter yet.
            var ordered = Ordered(root, _parameter, _row, _ownerOrdinal, locator);

            var coordinates = locator
                .Select(property => Expression.Convert(
                    MySqlGraphProjection.Property(_row, property),
                    typeof(object)))
                .ToList();

            if (_parents is not null)
            {
                coordinates.Add(Expression.Convert(_ownerOrdinal, typeof(object)));
            }

            var candidate = Expression.New(
                typeof(MySqlGraphCandidate)
                    .GetConstructors()
                    .Single(),
                Expression.NewArrayInit(typeof(object), coordinates));

            var query = MySqlGraphSourceQuery.Select<MySqlGraphCandidate>(
                ordered,
                Expression.Lambda(candidate, _parameter));

            if (_address is null)
            {
                query = query.Skip(_offset);
            }

            var capacity = Math.Min(maximum, 128);

            if (session.Execution.RemainingRetainedRecords is { } remaining)
            {
                capacity = (int)Math.Min(capacity, Math.Max(1, (remaining - 4) / 4));
            }

            using var candidates = await MySqlGraphRows<MySqlGraphCandidate>
                .ReadAsync(
                    query,
                    session.Execution,
                    capacity,
                    cancellationToken)
                .ConfigureAwait(false);

            session.Validate(cancellationToken);

            if (candidates is null
                || candidates.Count == 0)
            {
                return null;
            }

            var page = await _owner
                .ProjectAsync(
                    _source,
                    _roles,
                    _root,
                    _parameter,
                    _row,
                    _ownerOrdinal,
                    candidates.Rows,
                    cancellationToken,
                    _parents)
                .ConfigureAwait(false);

            if (_address is null)
            {
                _offset = checked(_offset + candidates.Count);
            }
            else
            {
                _address.MoveAfter(0, candidates[candidates.Count - 1].Locator);
            }

            return page;
        }
    }

    private sealed class CandidateReservation : IDisposable
    {
        private readonly int _count;
        private readonly GraphExecutionScope _execution;
        private bool _transferred;

        internal CandidateReservation(
            GraphExecutionScope execution,
            int count
        )
        {
            execution.Retain(count);
            _execution = execution;
            _count = count;
        }

        public void Dispose()
        {
            if (!_transferred)
            {
                _execution.Release(_count);
            }
        }

        internal void Transfer() => _transferred = true;
    }
}

/// <summary>Keeps native parent and child occurrences in one EF query without entity materialization.</summary>
internal sealed record MySqlGraphFeaturePair<TParent, TChild>(
    TParent Parent,
    TChild Child
);
