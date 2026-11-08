namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Shares native endpoint membership across ordinary reads and actual protected source roots.</summary>
internal static class MySqlGraphEndpointMembership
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
                    MySqlGraphProjection.Equal(
                        MySqlGraphProjection.Property(edge, endpoint.DependentForeignKey[component]),
                        MySqlGraphProjection.Property(node, endpoint.PrincipalKey[component])));
            }
        }
        else
        {
            return MySqlGraphCanonicalIdentity.Equal(endpoint, edge, source.Key!, node);
        }

        return match;
    }

    /// <summary>Builds native existence and claim counts from the caller's actual qualified source roots.</summary>
    internal static (Expression Exists, Expression Claims) Bind(
        IReadOnlyList<GraphSourceDescriptor> sources,
        GraphKeyDescriptor endpoint,
        Expression edge,
        Func<GraphSourceDescriptor, IQueryable> rootFactory
    )
    {
        var selected = new List<(GraphSourceDescriptor Source, IQueryable Root)>();
        Expression exists = Expression.Constant(false);

        // WHY: Bind folds sources operands into the native expression tree in their current order.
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
            var matched = MySqlGraphSourceQuery.Where(
                root,
                Expression.Lambda(Match(endpoint, source, edge, row), row));

            selected.Add((source, matched));
            exists = Expression.OrElse(exists, MySqlGraphSourceQuery.Any(matched));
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

        for (var firstIndex = 0; firstIndex < selected.Count; firstIndex++)
        {
            var first = selected[firstIndex];
            var left = Expression.Parameter(first.Root.ElementType, "firstPrincipal");

            for (var secondIndex = firstIndex; secondIndex < selected.Count; secondIndex++)
            {
                var second = selected[secondIndex];
                var right = Expression.Parameter(second.Root.ElementType, "secondPrincipal");
                var different = Expression.Not(
                    MySqlGraphPhysicalIdentity.Same(
                        first.Source,
                        left,
                        second.Source,
                        right));

                var other = MySqlGraphSourceQuery.Any(second.Root, Expression.Lambda(different, right));
                ambiguous = Expression.OrElse(
                    ambiguous,
                    MySqlGraphSourceQuery.Any(first.Root, Expression.Lambda(other, left)));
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
    )
    {
        Expression ambiguous = Expression.Constant(false);

        // WHY: DifferentClaim folds sources operands into the native expression tree in their current order.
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
                Expression.Not(MySqlGraphPhysicalIdentity.Same(anchor, row, source, other)));

            ambiguous = Expression.OrElse(
                ambiguous,
                MySqlGraphSourceQuery.Any(root, Expression.Lambda(predicate, other)));
        }

        return ambiguous;
    }
}
