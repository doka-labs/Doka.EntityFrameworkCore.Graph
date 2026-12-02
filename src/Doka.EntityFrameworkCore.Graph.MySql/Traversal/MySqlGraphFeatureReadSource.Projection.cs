namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>
{
    private async Task QualifyAsync(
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

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Projects each candidate's ordinal, owner, role values, key, edge facts and locator.</summary>
    private IQueryable<GraphRelationalFeatureRow<TNodeKey>> FeatureRows(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphRoleDescriptor> roles,
        IQueryable query,
        ParameterExpression parameter,
        Expression row,
        Expression ownerOrdinal,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<MySqlGraphCandidate> candidates
    )
    {
        var ordinal = Ordinal(row, ownerOrdinal, locator, candidates);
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

        return MySqlGraphSourceQuery.Select<GraphRelationalFeatureRow<TNodeKey>>(
            query,
            Expression.Lambda(body, parameter));
    }

    /// <summary>Requires exactly one row per candidate, in candidate order.</summary>
    private static MySqlGraphRows<GraphRelationalFeatureRow<TNodeKey>> Ordered(
        MySqlGraphRows<GraphRelationalFeatureRow<TNodeKey>>? rows,

        // WHY: The candidate count is the exact number of ordered rows expected.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        int count
    )
    {
        if (rows is null
            || rows.Count != count)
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

        return rows;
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
        var selected = FeatureRows(
            source,
            roles,
            query,
            parameter,
            row,
            ownerOrdinal,
            locator,
            candidates);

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
                Ordered(rows, candidates.Count),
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

        var key = GraphRelationalCanonicalIdentity.ParentKey(source);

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
}
