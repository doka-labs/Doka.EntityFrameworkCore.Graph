namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves selected physical witnesses across equivalent mapped source aliases.</summary>
internal static class GraphRelationalAdjacencyIdentity
{
    /// <summary>Retains original-driven native seeks while testing complete correlated arc ownership.</summary>
    internal static Expression HasOriginal(
        IQueryable arcs,
        LambdaExpression predicate
    )
    {
        // WHY: Pulling EXISTS into an arc-led semijoin can rescan the generation for every bounded
        // original batch. The scalar aggregate preserves correlation without changing its predicate.
        var count = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.LongCount),
            [arcs.ElementType],
            arcs.Expression,
            Expression.Quote(predicate));

        return Expression.GreaterThan(count, Expression.Constant(0L));
    }

    /// <summary>Correlates a named arc with the original key before resolving its complete owner witness.</summary>
    internal static Expression LogicalOriginal(
        IEntityType arcType,
        Expression arc,
        GraphSourceDescriptor source,
        Expression original
    )
    {
        var key = source.Key
            ?? throw GraphRelationalAdjacencyState.Invalid(
                "A named original requires its complete logical key.");

        Expression match = Expression.Constant(true);

        for (var index = 0; index < key.Components.Count; index++)
        {
            var name = "L" + index.ToString(CultureInfo.InvariantCulture);
            var property = arcType.FindProperty(name)
                ?? throw GraphRelationalAdjacencyState.Invalid(
                    "A named arc omitted a complete logical original coordinate.");

            match = Expression.AndAlso(
                match,
                GraphRelationalProjection.Equal(
                    GraphRelationalProjection.Property(arc, property),
                    GraphRelationalProjection.Component(key, index, original)));
        }

        return match;
    }

    /// <summary>
    /// Resolves the corresponding actual scalar column without confusing a CLR member with an address.
    /// </summary>
    internal static IProperty PropertyFor(
        GraphSourceDescriptor source,
        IProperty principal,
        StoreObjectIdentifier table
    )
    {
        if (source.Metadata == principal.DeclaringType)
        {
            return principal;
        }

        var name = principal.GetColumnName(table)
            ?? throw GraphRelationalAdjacencyState.Invalid("A selected principal has no actual physical column.");

        var matches = source
            .Metadata
            .GetProperties()
            .Where(property => property.GetColumnName(table) == name)
            .ToArray();

        return matches.Length == 1
            ? matches[0]
            : throw GraphRelationalAdjacencyState.Invalid(
                "A source alias does not preserve one complete selected physical coordinate.");
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>
    /// Rebinds a detached scalar through its actual codec when equivalent aliases use different members.
    /// </summary>
    internal static object? Value(
        GraphRelationalMutationRow row,
        IProperty principal,
        StoreObjectIdentifier table
    )
    {
        var actual = PropertyFor(row.Source, principal, table);
        var value = row.Value(actual);

        if (actual == principal)
        {
            return value;
        }

        var from = actual.GetRelationalTypeMapping();
        var to = principal.GetRelationalTypeMapping();
        var provider = from.Converter is { } encode
            ? encode.ConvertToProvider(value)
            : value;

        return to.Converter is { } decode
            ? decode.ConvertFromProvider(provider)
            : provider;
    }

    /// <summary>
    /// Distinguishes equivalent population aliases from separate literal-selected canonical populations.
    /// </summary>
    internal static bool SameCanonicalShape(
        GraphSourceDescriptor first,
        GraphSourceDescriptor second
    )
    {
        if (first.Key is not { } left
            || second.Key is not { } right
            || left.CanonicalType != right.CanonicalType
            || left.Components.Count != right.Components.Count)
        {
            return false;
        }

        var table = StoreObjectIdentifier.Create(first.Metadata, StoreObjectType.Table);

        if (table is null
            || table != StoreObjectIdentifier.Create(second.Metadata, StoreObjectType.Table))
        {
            return false;
        }

        for (var index = 0; index < left.Components.Count; index++)
        {
            var a = left.Components[index];
            var b = right.Components[index];

            if (a.Literal is { } literal)
            {
                if (b.Literal is null
                    || !Equals(literal, b.Literal))
                {
                    return false;
                }
            }
            else if (a.Property is not { } property
                || b.Property is not { } other
                || property.Metadata.GetColumnName(table.Value) != other.Metadata.GetColumnName(table.Value))
            {
                return false;
            }
        }

        return true;
    }
}
