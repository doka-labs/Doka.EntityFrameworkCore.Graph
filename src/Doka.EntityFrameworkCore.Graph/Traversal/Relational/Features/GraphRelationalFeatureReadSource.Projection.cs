namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>
{
    private async Task QualifyAsync(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphRoleDescriptor> roles,
        CancellationToken cancellationToken
    )
    {
        _session.Validate(_session.Execution, cancellationToken);
        var closure = GraphSourceScope.RequiredSources(_request.Binding.Descriptor, source);
        var dependencies = new GraphRelationalSourceDependencies(_session.Context.Model);

        // WHY: Keep ordered index access to qualify frozen source dependencies and roles in their stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < closure.Count; sourceIndex++)
        {
            var entities = GraphRelationalSourceDependencies.CollectSource(closure[sourceIndex]);

            // WHY: Keep ordered index access to qualify frozen source dependencies and roles in their stored order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var entityIndex = 0; entityIndex < entities.Count; entityIndex++)
            {
                dependencies.Add(entities[entityIndex]);
            }
        }

        // WHY: Keep ordered index access to qualify frozen source dependencies and roles in their stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var roleIndex = 0; roleIndex < roles.Count; roleIndex++)
        {
            dependencies.Visit(roles[roleIndex].Expression);
        }

        await _session
            .RequireReadViewAsync(dependencies.Entities, cancellationToken)
            .ConfigureAwait(false);

        await _source
            .Identity
            .QualifyNativeSourceAsync(source, _session, _source.Platform, cancellationToken)
            .ConfigureAwait(false);

        await QualifyKeyAsync(source.GraphKey, cancellationToken)
            .ConfigureAwait(false);

        await QualifyKeyAsync(source.Key, cancellationToken)
            .ConfigureAwait(false);

        await QualifyKeyAsync(source.SourceKey, cancellationToken)
            .ConfigureAwait(false);

        await QualifyKeyAsync(source.TargetKey, cancellationToken)
            .ConfigureAwait(false);

        // WHY: Keep ordered index access to qualify frozen source dependencies and roles in their stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var roleIndex = 0; roleIndex < source.Roles.Count; roleIndex++)
        {
            await QualifyKeyAsync(source.Roles[roleIndex].KeyBinding, cancellationToken)
                .ConfigureAwait(false);
        }

        return;

        async ValueTask QualifyKeyAsync(
            GraphKeyDescriptor? key,
            CancellationToken operationCancellationToken
        )
        {
            if (key is null)
            {
                return;
            }

            // WHY: Keep ordered index access to qualify frozen source dependencies and roles in their stored order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < key.Components.Count; index++)
            {
                _ = await _session
                    .QualifyWorkspaceCoordinateAsync(
                        _request.Binding.Descriptor,
                        key.Components[index],
                        operationCancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private async ValueTask<Page> ProjectAsync(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphRoleDescriptor> roles,
        IQueryable root,
        ParameterExpression parameter,
        Expression row,
        Expression ownerOrdinal,
        IReadOnlyList<GraphRelationalCandidate> candidates,
        CancellationToken cancellationToken,
        Page? parents = null
    )
    {
        var locator = GraphRelationalSourceQuery.Locator(source);
        var query = SelectAddresses(root, parameter, row, ownerOrdinal, locator, candidates);
        var ordinal = Ordinal(row, ownerOrdinal, locator, candidates);
        var values = new Expression[roles.Count];

        for (var index = 0; index < roles.Count; index++)
        {
            values[index] = Expression.Convert(
                GraphRelationalFeatureProjection.Read(roles[index], row),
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
            Expression.Convert(key, typeof(object)),
            facts,
            GraphRelationalProjection.Locator(row, locator));

        var selected = GraphRelationalSourceQuery.Select<GraphRelationalFeatureRow<TNodeKey>>(
            query,
            Expression.Lambda(body, parameter));

        using var reservation = new CandidateReservation(_session.Execution, checked(candidates.Count + 1));

        if (_session.Execution.RemainingRetainedRecords is { } remaining
            && remaining < candidates.Count + 2L)
        {
            throw _session.Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
        }

        var rows = await GraphRelationalRows<GraphRelationalFeatureRow<TNodeKey>>
            .ReadAsync(
                selected,
                _session.Execution,
                checked(candidates.Count + 1),
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            _session.Validate(_session.Execution, cancellationToken);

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

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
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

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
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
            var kind = GraphRelationalProjection.EdgeKind(source, row, _request.Binding.Descriptor.Kind);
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

        var key = GraphRelationalCanonicalIdentity.ParentKey(source);

        return key is null
            ? Expression.Constant(null, typeof(object))
            : GraphRelationalProjection.ReadKey(key, row);
    }

    private Expression EdgeFacts(
        GraphSourceDescriptor source,
        Expression row
    )
    {
        if (source.Kind is not GraphSourceKind.Edge)
        {
            return Expression.Constant(null, typeof(GraphRelationalEdgeRow<TNodeKey>));
        }

        var from = _source.Identity.Endpoint(source.SourceKey!, row);
        var to = _source.Identity.Endpoint(source.TargetKey!, row);
        var kind = GraphRelationalProjection.EdgeKind(source, row, _request.Binding.Descriptor.Kind);
        var key = _request.Binding.Descriptor.IsMultigraph
            ? GraphRelationalProjection.ReadKey(source.Key!, row)
            : Expression.New(
                typeof(SimpleEdgeKey<TNodeKey>)
                    .GetConstructors()
                    .Single(),
                from.Key,
                to.Key,
                kind);

        var admission = _source.Identity.EdgeAdmission(source, row, from.Key, to.Key, key, kind);

        return Expression.New(
            typeof(GraphRelationalEdgeRow<TNodeKey>)
                .GetConstructors()
                .Single(),
            from.Key,
            to.Key,
            kind,
            from.Exists,
            to.Exists,
            from.Admitted,
            to.Admitted,
            admission,
            from.Claims,
            to.Claims);
    }

    private static IQueryable SelectAddresses(
        IQueryable root,
        ParameterExpression parameter,
        Expression row,
        Expression ownerOrdinal,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<GraphRelationalCandidate> candidates
    )
    {
        Expression match = Expression.Constant(false);

        // WHY: Build admitted address alternatives by index in their existing left-associated expression shape.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < candidates.Count; index++)
        {
            match = Expression.OrElse(match, Address(row, ownerOrdinal, locator, candidates[index]));
        }

        var selected = GraphRelationalSourceQuery.Where(root, Expression.Lambda(match, parameter));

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
            ? root.Provider.CreateQuery(
                Expression.Call(
                    typeof(Queryable),
                    nameof(Queryable.OrderBy),
                    [root.ElementType, ownerOrdinal.Type],
                    root.Expression,
                    Expression.Quote(Expression.Lambda(ownerOrdinal, parameter))))
            : root;

        // WHY: Keep ordered index access to apply physical locator ordering in its existing coordinate order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < locator.Count; index++)
        {
            var value = GraphRelationalProjection.Property(row, locator[index]);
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
        GraphRelationalCandidate candidate
    )
    {
        var address = GraphRelationalSourceQuery.Address(
            row,
            locator,
            candidate
                .Locator
                .AsSpan(0, locator.Count)
                .ToArray());

        return candidate.Locator.Length == locator.Count
            ? address
            : Expression.AndAlso(
                address,
                Expression.Equal(ownerOrdinal, Expression.Constant((int)candidate.Locator[locator.Count]!)));
    }

    private static Expression Ordinal(
        Expression row,
        Expression ownerOrdinal,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<GraphRelationalCandidate> candidates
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
}
