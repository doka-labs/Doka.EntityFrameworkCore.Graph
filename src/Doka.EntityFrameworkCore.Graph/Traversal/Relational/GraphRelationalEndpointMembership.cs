namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Builds scoped endpoint membership and ambiguity witnesses in native SQL.</summary>
internal static class GraphRelationalEndpointMembership
{
    /// <summary>Matches the declared complete direct tuple or selected principal join without a CLR key.</summary>
    internal static Expression Match(
        GraphKeyDescriptor endpoint,
        GraphSourceDescriptor source,
        Expression edge,
        ParameterExpression node
    )
    {
        Expression match = Expression.Constant(true);

        if (endpoint.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
        {
            for (var component = 0; component < endpoint.DependentForeignKey.Count; component++)
            {
                match = Expression.AndAlso(
                    match,
                    GraphRelationalProjection.Equal(
                        GraphRelationalProjection.Property(edge, endpoint.DependentForeignKey[component]),
                        GraphRelationalProjection.Property(node, endpoint.PrincipalKey[component])));
            }
        }
        else
        {
            return GraphRelationalCanonicalIdentity.Equal(endpoint, edge, source.Key!, node);
        }

        return match;
    }

    /// <summary>Builds native existence and claim counts from the caller's actual qualified source roots.</summary>
    internal static (Expression Exists, Expression Claims) Bind(
        IReadOnlyList<GraphSourceDescriptor> sources,
        GraphKeyDescriptor endpoint,
        Expression edge,
        Func<GraphSourceDescriptor, IQueryable> rootFactory
    ) => Bind(sources, endpoint, edge, rootFactory, GraphRelationalPhysicalIdentity.TableSelector);

    /// <summary>Applies the shared claim policy using actual source roots and provider table facts.</summary>
    /// <param name="sources">Candidate sources in their existing declared order.</param>
    /// <param name="endpoint">The selected complete endpoint binding.</param>
    /// <param name="edge">The actual edge row expression.</param>
    /// <param name="rootFactory">The caller's existing qualified source-root supplier.</param>
    /// <param name="physicalTables">The cached provider-specific physical table selector.</param>
    /// <returns>Native existence and absent, one, or ambiguous claim expressions.</returns>
    internal static (Expression Exists, Expression Claims) Bind(
        IReadOnlyList<GraphSourceDescriptor> sources,
        GraphKeyDescriptor endpoint,
        Expression edge,
        Func<GraphSourceDescriptor, IQueryable> rootFactory,
        Func<IEntityType, StoreObjectIdentifier[]> physicalTables
    )
    {
        List<(GraphSourceDescriptor Source, IQueryable Root)> selected = [];
        Expression exists = Expression.Constant(false);

        // WHY: Keep ordered index access to bind source and witness metadata in its stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index];

            if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)
                || (endpoint.PrincipalSourcePath is { } principal && principal != source.Path))
            {
                continue;
            }

            var root = rootFactory(source);
            var row = Expression.Parameter(root.ElementType, "principal");
            var matched = GraphRelationalSourceQuery.Where(
                root,
                Expression.Lambda(Match(endpoint, source, edge, row), row));

            selected.Add((source, matched));
            exists = Expression.OrElse(exists, GraphRelationalSourceQuery.Any(matched));
        }

        if (selected.Count == 0)
        {
            return (exists, Expression.Constant(0));
        }

        if (selected.Count == 1)
        {
            var root = selected[0].Root;
            var count = Expression.Call(
                typeof(Queryable),
                nameof(Queryable.Count),
                [root.ElementType],
                root.Expression);

            return (exists, count);
        }

        Expression ambiguous = Expression.Constant(false);

        // WHY: Include same-source pairs because one alias can match distinct physical principals;
        // complete primary-key comparison excludes pairing a physical row with itself.
        for (var firstIndex = 0; firstIndex < selected.Count; firstIndex++)
        {
            var first = selected[firstIndex];
            var left = Expression.Parameter(first.Root.ElementType, "firstPrincipal");

            for (var secondIndex = firstIndex; secondIndex < selected.Count; secondIndex++)
            {
                var second = selected[secondIndex];
                var right = Expression.Parameter(second.Root.ElementType, "secondPrincipal");
                var different = Expression.Not(
                    GraphRelationalPhysicalIdentity.Same(
                        first.Source,
                        left,
                        second.Source,
                        right,
                        physicalTables));

                var other = GraphRelationalSourceQuery.Any(second.Root, Expression.Lambda(different, right));
                ambiguous = Expression.OrElse(
                    ambiguous,
                    GraphRelationalSourceQuery.Any(first.Root, Expression.Lambda(other, left)));
            }
        }

        // WHY: Consumers need absent/one/ambiguous, not an exact distinct count. This native
        // relation accepts overlapping aliases without materializing or encoding a graph key set.
        return (exists, Expression.Condition(
            exists,
            Expression.Condition(ambiguous, Expression.Constant(2), Expression.Constant(1)),
            Expression.Constant(0)));
    }

    /// <summary>Detects a matching canonical claim made by a different complete physical principal.</summary>
    internal static Expression DifferentClaim(
        IReadOnlyList<GraphSourceDescriptor> sources,
        GraphSourceDescriptor anchor,
        Expression row,
        Func<GraphSourceDescriptor, IQueryable> rootFactory
    ) => DifferentClaim(sources, anchor, row, rootFactory, GraphRelationalPhysicalIdentity.TableSelector);

    /// <summary>Applies shared ambiguity rules using actual source roots and provider table facts.</summary>
    /// <param name="sources">Candidate sources in their existing declared order.</param>
    /// <param name="anchor">The actual physical source of the anchor row.</param>
    /// <param name="row">The qualified anchor row expression.</param>
    /// <param name="rootFactory">The caller's existing qualified source-root supplier.</param>
    /// <param name="physicalTables">The cached provider-specific physical table selector.</param>
    /// <returns>A native witness of a matching claim by a different complete physical principal.</returns>
    internal static Expression DifferentClaim(
        IReadOnlyList<GraphSourceDescriptor> sources,
        GraphSourceDescriptor anchor,
        Expression row,
        Func<GraphSourceDescriptor, IQueryable> rootFactory,
        Func<IEntityType, StoreObjectIdentifier[]> physicalTables
    )
    {
        Expression ambiguous = Expression.Constant(false);

        // WHY: Keep ordered index access to inspect competing source claims in their stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index];

            if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
            {
                continue;
            }

            var root = rootFactory(source);
            var other = Expression.Parameter(root.ElementType, "otherPrincipal");
            var predicate = Expression.AndAlso(
                Match(anchor.Key!, source, row, other),
                Expression.Not(GraphRelationalPhysicalIdentity.Same(anchor, row, source, other, physicalTables)));

            ambiguous = Expression.OrElse(
                ambiguous,
                GraphRelationalSourceQuery.Any(root, Expression.Lambda(predicate, other)));
        }

        return ambiguous;
    }
}
