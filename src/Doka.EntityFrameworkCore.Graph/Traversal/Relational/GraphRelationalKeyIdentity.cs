namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Composes native comparison over complete qualified canonical coordinate families.</summary>
internal static partial class GraphRelationalCanonicalIdentity
{
    /// <summary>Compares every declared coordinate of two complete direct canonical row tuples.</summary>
    internal static Expression Equal(
        GraphKeyDescriptor first,
        Expression left,
        GraphKeyDescriptor second,
        Expression right
    )
    {
        Expression match = Expression.Constant(true);

        for (var index = 0; index < first.Components.Count; index++)
        {
            match = Expression.AndAlso(
                match,
                Equal(first.Components[index], left, second.Components[index], right));
        }

        return match;
    }

    /// <summary>Compares one mapped or declared-literal coordinate without constructing a CLR key.</summary>
    internal static Expression Equal(
        GraphKeyComponentDescriptor first,
        Expression left,
        GraphKeyComponentDescriptor second,
        Expression right
    )
    {
        var firstValue = GraphRelationalProjection.Component(first, left);
        var secondValue = GraphRelationalProjection.Component(second, right);

        // WHY: Source scopes and endpoint/owner families share one literal evaluation boundary;
        // mapped row operands retain their ordinary native property comparison.
        return first.Literal is not null && second.Literal is not null
            ? GraphRelationalProjection.EqualLiterals(firstValue, secondValue)
            : GraphRelationalProjection.Equal(firstValue, secondValue);
    }
}

/// <summary>Resolves overlapping source aliases using complete mapped physical correspondence.</summary>
internal static class GraphRelationalPhysicalIdentity
{
    /// <summary>Returns native equality over every actual primary coordinate, or false for different tables.</summary>
    internal static Expression Same(
        GraphSourceDescriptor first,
        Expression left,
        GraphSourceDescriptor second,
        Expression right
    )
    {
        var correspondence = Correspondence(first, second);

        if (correspondence is null)
        {
            return Expression.Constant(false);
        }

        Expression same = Expression.Constant(true);

        // WHY: Compose native equality by correspondence index while preserving the left-associated expression shape.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < correspondence.Count; index++)
        {
            var pair = correspondence[index];
            same = Expression.AndAlso(
                same,
                GraphRelationalProjection.Equal(
                    GraphRelationalProjection.Property(left, pair.First),
                    GraphRelationalProjection.Property(right, pair.Second)));
        }

        return same;
    }

    /// <summary>Resolves actual mapped counterpart columns once, never by canonical key or CLR member name.</summary>
    internal static IReadOnlyList<(IProperty First, IProperty Second)>? Correspondence(
        GraphSourceDescriptor first,
        GraphSourceDescriptor second
    )
    {
        var firstKey = first.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Unqualified("A native physical principal has no complete primary locator.");

        var secondKey = second.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Unqualified("A native physical principal has no complete primary locator.");

        if (ReferenceEquals(first.Metadata, second.Metadata))
        {
            return firstKey
                .Select(property => (First: property, Second: property))
                .ToArray();
        }

        var firstTables = first
            .Metadata
            .GetTableMappings()
            .Select(mapping => StoreObjectIdentifier.Table(mapping.Table.Name, mapping.Table.Schema))
            .Distinct()
            .ToArray();

        var secondTables = second
            .Metadata
            .GetTableMappings()
            .Select(mapping => StoreObjectIdentifier.Table(mapping.Table.Name, mapping.Table.Schema))
            .Distinct()
            .ToArray();

        if (firstTables.Length != 1
            || secondTables.Length != 1)
        {
            throw Unqualified("Cross-source physical aliases need one qualified complete native table correspondence.");
        }

        var store = firstTables[0];

        if (store != secondTables[0])
        {
            return null;
        }

        if (firstKey.Count != secondKey.Count)
        {
            throw Unqualified("Physical aliases have incompatible complete primary-coordinate counts.");
        }

        var result = new (IProperty First, IProperty Second)[firstKey.Count];

        for (var index = 0; index < result.Length; index++)
        {
            var property = firstKey[index];
            var column = property.GetColumnName(store)
                ?? throw Unqualified("A physical primary coordinate has no native column.");

            var candidates = secondKey
                .Where(candidate => candidate.GetColumnName(store) == column)
                .ToArray();

            if (candidates.Length != 1
                || candidates[0].ClrType != property.ClrType
                || property.IsNullable
                || candidates[0].IsNullable)
            {
                throw Unqualified("A physical alias has no complete compatible native primary counterpart.");
            }

            result[index] = (property, candidates[0]);
        }

        return result;
    }

    private static GraphQueryException Unqualified(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);
}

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
    )
    {
        var selected = new List<(GraphSourceDescriptor Source, IQueryable Root)>();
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
                        right));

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
                Expression.Not(GraphRelationalPhysicalIdentity.Same(anchor, row, source, other)));

            ambiguous = Expression.OrElse(
                ambiguous,
                GraphRelationalSourceQuery.Any(root, Expression.Lambda(predicate, other)));
        }

        return ambiguous;
    }
}
