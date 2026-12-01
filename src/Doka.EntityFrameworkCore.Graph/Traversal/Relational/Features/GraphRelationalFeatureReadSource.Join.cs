namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Projects the exact already charged original edge candidates without rescanning incidents.</summary>
    internal async ValueTask<Page> ProjectEdgesAsync(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphRelationalCandidate> candidates,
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
        var selected = GraphRelationalSourceQuery.Where(childRoot, Expression.Lambda(predicate, childRow));
        var pairType = typeof(GraphRelationalFeaturePair<,>).MakeGenericType(parent.Type, childRow.Type);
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
                pairType.GetProperty(nameof(GraphRelationalFeaturePair<,>.Parent))!,
                pairType.GetProperty(nameof(GraphRelationalFeaturePair<,>.Child))!),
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
        var actual = Expression.Property(pair, nameof(GraphRelationalFeaturePair<,>.Child));
        var owner = Expression.Property(pair, nameof(GraphRelationalFeaturePair<,>.Parent));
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

                var owned = GraphRelationalProjection.EqualComponents(
                    key,
                    feature,
                    GraphRelationalProjection.Split(key, identity));

                var parts = GraphRelationalCanonicalIdentity.ReadSimpleKey(
                    GraphSourceKey.FromTracked(key.CanonicalType, identity));

                if (parts.Kind is EdgeKind.Undirected)
                {
                    var reverse = GraphRelationalCanonicalIdentity.CreateSimpleKey(
                        key.CanonicalType,
                        parts.Second,
                        parts.First,
                        parts.Kind);

                    owned = Expression.OrElse(
                        owned,
                        GraphRelationalProjection.EqualComponents(
                            key,
                            feature,
                            GraphRelationalProjection.Split(key, reverse)));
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
            match = GraphRelationalCanonicalIdentity.FeatureOwner(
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
                GraphRelationalNativeGraphDomains.EqualScopes(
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
        _session.Validate(_session.Execution, CancellationToken.None);

        if (_request.Binding.Descriptor.Sources.All(value => !ReferenceEquals(value, source))
            || roles.Any(role => source.Roles.All(value => !ReferenceEquals(value, role))))
        {
            throw Invalid("Feature reads require actual sources and roles of the bound graph definition.");
        }
    }
}
