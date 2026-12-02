namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Composes explicit mapped Host entity projections without changing graph admission or tracking.</summary>
internal static class GraphRelationalEntityProjection
{
    private const string ResultEntityMember = nameof(GraphRelationalEntityResult<>.Entity);
    private const string ResultMember = nameof(GraphRelationalEntityResult<>.Result);
    private const string SourceOriginalMember = nameof(GraphRelationalEntitySource<,>.Original);
    private const string SourceEntityMember = nameof(GraphRelationalEntitySource<,>.Entity);

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    internal static GraphQueryRelation<TEntity> Select<TGraphKey, TNodeKey, TEdgeKey, TEntity>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphQueryRelation<NodeReference<TGraphKey, TNodeKey>> nodes,
        Func<GraphSourceDescriptor, IQueryable> rootFactory,
        bool singleResultRoot = false
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TEntity : class
    {
        var populations = request
            .Binding
            .Descriptor
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Node
                or GraphSourceKind.HostNode)
            .ToArray();

        IQueryable<GraphRelationalEntityResult<TEntity>>? combined = null;
        Expression? correlatedEntities = null;
        var raw = (IQueryable<Dictionary<string, object>>)nodes.Raw;
        var result = Expression.Parameter(raw.ElementType, "nodeResult");
        var reference = GraphQueryExpression.Replace(nodes.Selector.Body, nodes.Selector.Parameters[0], result);
        var nodeKey = reference is NewExpression constructor
            ? constructor.Arguments[1]
            : Expression.Property(reference, "Key");

        Expression previouslyMatched = Expression.Constant(false);
        List<ProjectionPopulation>? preceding = singleResultRoot
            ? null
            : [];

        foreach (var source in populations)
        {
            foreach (var projection in Projections<TEntity>(source))
            {
                var root = rootFactory(source);
                var original = Expression.Parameter(root.ElementType, "entitySource");
                var conditional = source.Roles.FirstOrDefault(role => role.Kind is GraphRoleKind.EntityProjection
                    && role.Name == projection.Name
                    && role.Flags.HasFlag(GraphRoleFlags.ConditionalProjection));

                var entity = GraphRelationalProjection.Apply(projection.Expression!, original);

                if (singleResultRoot)
                {
                    (correlatedEntities, previouslyMatched) = AddCorrelated<TEntity>(
                        correlatedEntities,
                        previouslyMatched,
                        root,
                        source.Key!,
                        nodeKey,
                        original,
                        conditional?.Expression,
                        entity);
                }
                else
                {
                    var admitted = AdmitSource(root, source.Key!, original, conditional?.Expression, preceding!);
                    var branch = JoinSource<TEntity>(
                        raw,
                        result,
                        nodeKey,
                        source.Key!,
                        admitted,
                        original,
                        entity);

                    combined = combined is null
                        ? branch
                        : combined.Concat(branch);

                    preceding!.Add(new ProjectionPopulation(source.Key!, root, conditional?.Expression));
                }
            }
        }

        if (correlatedEntities is not null)
        {
            combined = SelectCorrelated<TEntity>(raw, result, correlatedEntities);
        }

        if (combined is null)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "SelectEntities requires the explicitly mapped Host projection for this entity type.");
        }

        return CreateRelation(combined, nodes);
    }

    private static GraphRoleDescriptor[] Projections<TEntity>(
        GraphSourceDescriptor source
    ) => source
        .Roles
        .Where(role => role.Kind is GraphRoleKind.EntityProjection
            && role.ValueType == typeof(TEntity)
            && role.Expression is not null
            && !role.Flags.HasFlag(GraphRoleFlags.ConditionalProjection))
        .ToArray();

    /// <summary>Rebases the node orders onto the entity result row and exposes the projected entity.</summary>
    private static GraphQueryRelation<TEntity> CreateRelation<TGraphKey, TNodeKey, TEntity>(
        IQueryable<GraphRelationalEntityResult<TEntity>> combined,
        GraphQueryRelation<NodeReference<TGraphKey, TNodeKey>> nodes
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEntity : class
    {
        var row = Expression.Parameter(typeof(GraphRelationalEntityResult<TEntity>), "entityResult");
        var carrier = Expression.Property(row, ResultMember);

        GraphQueryOrder[] Rebase(
            IReadOnlyList<GraphQueryOrder> terms
        ) => terms
            .Select(term =>
                term with
                {
                    Key = Expression.Lambda(
                        GraphQueryExpression.Replace(
                            term.Key.Body,
                            term.Key.Parameters[0],
                            carrier),
                        row),
                })

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        var order = Rebase(nodes.IdentityOrder);
        var defaults = Rebase(nodes.RawOrder);

        return GraphQueryRelation.Create(
            combined,
            Expression.Lambda<Func<GraphRelationalEntityResult<TEntity>, TEntity>>(
                Expression.Property(row, ResultEntityMember),
                row),
            order,
            defaults,
            nodes.AscendingNullsFirst);
    }

    /// <summary>Appends one correlated projection branch that admits only rows no earlier branch matched.</summary>
    private static (Expression Entities, Expression PreviouslyMatched) AddCorrelated<TEntity>(
        Expression? correlatedEntities,
        Expression previouslyMatched,
        IQueryable root,
        GraphKeyDescriptor key,
        Expression nodeKey,
        ParameterExpression original,
        LambdaExpression? conditional,
        Expression entity
    )
        where TEntity : class
    {
        var match = KeyMatch(key, nodeKey, original);

        if (conditional is { } applies)
        {
            match = Expression.AndAlso(match, GraphRelationalProjection.Apply(applies, original));
        }

        match = Expression.AndAlso(Expression.Not(previouslyMatched), match);
        var admitted = GraphRelationalSourceQuery.Where(root, Expression.Lambda(match, original));
        var branch = GraphRelationalSourceQuery.Select<TEntity>(
                admitted,
                Expression.Lambda(entity, original))
            .Expression;

        var entities = correlatedEntities is null
            ? branch
            : Expression.Call(
                typeof(Queryable),
                nameof(Queryable.Concat),
                [typeof(TEntity)],
                correlatedEntities,
                branch);

        return (entities, Expression.OrElse(
            previouslyMatched,
            GraphRelationalSourceQuery.Any(root, Expression.Lambda(match, original))));
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private static IQueryable<GraphRelationalEntityResult<TEntity>> SelectCorrelated<TEntity>(
        IQueryable<Dictionary<string, object>> raw,
        ParameterExpression result,
        Expression correlatedEntities
    )
        where TEntity : class
    {
        // WHY: MySQL cannot reopen a TEMPORARY result table in sibling UNION branches. Keep the result
        // root outside the correlated Host union so native LATERAL translation reads it exactly once.
        var entity = Expression.Parameter(typeof(TEntity), "projectedEntity");
        var collection = Expression.Lambda<Func<Dictionary<string, object>, IEnumerable<TEntity>>>(
            correlatedEntities,
            result);

        return raw.Provider.CreateQuery<GraphRelationalEntityResult<TEntity>>(
            Expression.Call(
                typeof(Queryable),
                nameof(Queryable.SelectMany),
                [result.Type, typeof(TEntity), typeof(GraphRelationalEntityResult<TEntity>)],
                raw.Expression,
                Expression.Quote(collection),
                Expression.Quote(
                    Expression.Lambda(
                        EntityResult<TEntity>(result, entity),
                        result,
                        entity))));
    }

    /// <summary>Excludes earlier projection claims using the current source key without an outer result root.</summary>
    private static IQueryable AdmitSource(
        IQueryable root,
        GraphKeyDescriptor key,
        ParameterExpression original,
        LambdaExpression? conditional,
        IReadOnlyList<ProjectionPopulation> preceding
    )
    {
        var predicate = conditional is null
            ? Expression.Constant(true)
            : GraphRelationalProjection.Apply(conditional, original);

        var currentKey = GraphRelationalProjection.ReadKey(key, original);

        // WHY: Fold indexed preceding populations into the exclusion expression in their established order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < preceding.Count; index++)
        {
            var previous = preceding[index];
            var row = Expression.Parameter(previous.Root.ElementType, "previousEntitySource");
            var match = KeyMatch(previous.Key, currentKey, row);

            if (previous.Conditional is { } applies)
            {
                match = Expression.AndAlso(match, GraphRelationalProjection.Apply(applies, row));
            }

            // WHY: Precedence belongs to source/projection admission, before the selected Host's own filter.
            // This retains the established first-claim behavior without correlating a derived table to results.
            predicate = Expression.AndAlso(
                predicate,
                Expression.Not(GraphRelationalSourceQuery.Any(previous.Root, Expression.Lambda(match, row))));
        }

        return GraphRelationalSourceQuery.Where(root, Expression.Lambda(predicate, original));
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    /// <summary>Joins native canonical coordinates before selecting any detached Host entity.</summary>
    private static IQueryable<GraphRelationalEntityResult<TEntity>> JoinSource<TEntity>(
        IQueryable<Dictionary<string, object>> raw,
        ParameterExpression result,
        Expression nodeKey,
        GraphKeyDescriptor key,
        IQueryable admitted,
        ParameterExpression original,
        Expression entity
    )
        where TEntity : class
    {
        var projectionType = typeof(GraphRelationalEntitySource<,>).MakeGenericType(original.Type, typeof(TEntity));
        var projected = admitted.Provider.CreateQuery(
            Expression.Call(
                typeof(Queryable),
                nameof(Queryable.Select),
                [original.Type, projectionType],
                admitted.Expression,
                Expression.Quote(Expression.Lambda(SourceEntity(projectionType, original, entity), original))));

        var candidate = Expression.Parameter(projectionType, "projectedSource");
        var first = key.Components[0];
        var anchor = (BinaryExpression)GraphRelationalProjection.Equal(
            GraphKeyExpressionShape.ReadComponent(nodeKey, first.Path),
            GraphRelationalProjection.Component(first, Expression.Property(candidate, SourceOriginalMember)));

        var joinedType = typeof(GraphQueryJoinRow<,>).MakeGenericType(result.Type, projectionType);
        var pair = Expression.MemberInit(
            Expression.New(joinedType),
            Expression.Bind(joinedType.GetProperty("Outer")!, result),
            Expression.Bind(joinedType.GetProperty("Inner")!, candidate));

        var joined = raw.Provider.CreateQuery(
            Expression.Call(
                typeof(Queryable),
                nameof(Queryable.Join),
                [result.Type, projectionType, anchor.Left.Type, joinedType],
                raw.Expression,
                projected.Expression,
                Expression.Quote(Expression.Lambda(anchor.Left, result)),
                Expression.Quote(Expression.Lambda(anchor.Right, candidate)),
                Expression.Quote(Expression.Lambda(pair, result, candidate))));

        var row = Expression.Parameter(joinedType, "entityJoin");
        var resultRow = Expression.Property(row, "Outer");
        var sourceRow = Expression.Property(row, "Inner");
        var canonical = GraphQueryExpression.Replace(nodeKey, result, resultRow);
        Expression complete = Expression.Constant(true);

        // WHY: The first coordinate is only a SQL join anchor. Every remaining native coordinate is required
        // in this same branch before ordering, de-duplication, paging, materialization or entity admission.
        for (var index = 1; index < key.Components.Count; index++)
        {
            var component = key.Components[index];
            complete = Expression.AndAlso(
                complete,
                GraphRelationalProjection.Equal(
                    GraphKeyExpressionShape.ReadComponent(canonical, component.Path),
                    GraphRelationalProjection.Component(
                        component,
                        Expression.Property(sourceRow, SourceOriginalMember))));
        }

        if (key.Components.Count > 1)
        {
            joined = GraphRelationalSourceQuery.Where(joined, Expression.Lambda(complete, row));
        }

        return GraphRelationalSourceQuery.Select<GraphRelationalEntityResult<TEntity>>(
            joined,
            Expression.Lambda(
                EntityResult<TEntity>(resultRow, Expression.Property(sourceRow, SourceEntityMember)),
                row));
    }

    private static Expression KeyMatch(
        GraphKeyDescriptor key,
        Expression canonical,
        Expression row
    )
    {
        Expression match = Expression.Constant(true);

        // WHY: Fold indexed key components into the native match expression without changing conjunction order.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < key.Components.Count; index++)
        {
            var component = key.Components[index];
            match = Expression.AndAlso(
                match,
                GraphRelationalProjection.Equal(
                    GraphRelationalProjection.Component(component, row),
                    GraphKeyExpressionShape.ReadComponent(canonical, component.Path)));
        }

        return match;
    }

    private static MemberInitExpression EntityResult<TEntity>(
        Expression result,
        Expression entity
    )
        where TEntity : class => Expression.MemberInit(
        Expression.New(typeof(GraphRelationalEntityResult<TEntity>)),
        Expression.Bind(typeof(GraphRelationalEntityResult<TEntity>).GetProperty(ResultMember)!, result),
        Expression.Bind(typeof(GraphRelationalEntityResult<TEntity>).GetProperty(ResultEntityMember)!, entity));

    private static MemberInitExpression SourceEntity(
        Type type,
        Expression original,
        Expression entity
    ) => Expression.MemberInit(
        Expression.New(type),
        Expression.Bind(type.GetProperty(SourceOriginalMember)!, original),
        Expression.Bind(type.GetProperty(SourceEntityMember)!, entity));

    private readonly record struct ProjectionPopulation(
        GraphKeyDescriptor Key,
        IQueryable Root,
        LambdaExpression? Conditional
    );
}
