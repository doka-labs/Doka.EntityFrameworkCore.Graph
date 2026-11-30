namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphOrderedIndexSnapshot<TGraphKey, TNodeKey, TSortKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    private GraphNodeIndexTables Tables => _binding.Descriptor.Tables
        ?? throw new GraphMappingException("The selected index has no database storage mapping.");

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private IQueryable<Dictionary<string, object>> Select(
        GraphNodeIndexGenerationStore<TNodeKey> store,
        Selection selection
    )
    {
        var source = store.QueryOrdered(Generation, selection.Reverse);
        var row = Expression.Parameter(typeof(Dictionary<string, object>), "orderedIndexNode");
        Expression predicate = Expression.Constant(true);

        if (selection.Lower is { } lower)
        {
            predicate = Expression.AndAlso(
                predicate,
                Boundary(row, lower, true, selection.LowerInclusive, selection.AnchorOrdinal));
        }

        if (selection.Upper is { } upper)
        {
            predicate = Expression.AndAlso(
                predicate,
                Boundary(row, upper, false, selection.UpperInclusive, selection.AnchorOrdinal));
        }

        return source.Where(Expression.Lambda<Func<Dictionary<string, object>, bool>>(predicate, row));
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private IQueryable<Dictionary<string, object>> SelectNode(
        GraphNodeIndexGenerationStore<TNodeKey> store,
        TNodeKey nodeKey
    )
    {
        var input = _binding.Descriptor.Sources[0].SourcePath;
        var key = _binding.Execution.Descriptor.Sources.Single(source => source.Path == input)
                .Key
            ?? throw new GraphMappingException("The ordered index source has no complete node key.");

        var values = GraphRelationalProjection.Split(key, nodeKey);
        var tables = Tables;
        var row = Expression.Parameter(typeof(Dictionary<string, object>), "orderedIndexAnchor");
        Expression predicate = Expression.Constant(true);

        // WHY: Native equality resolves a complete reference through every actual stored key coordinate.
        for (var component = 0; component < values.Length; component++)
        {
            var property = Property(tables.NodeKeyColumns[component]);
            predicate = Expression.AndAlso(
                predicate,
                Expression.Equal(
                    GraphRelationalProjection.Property(row, property),
                    GraphRelationalProjection.Parameter(values[component], property.ClrType)));
        }

        return store
            .QueryNodes(Generation)
            .Where(Expression.Lambda<Func<Dictionary<string, object>, bool>>(predicate, row));
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private Expression Boundary(
        ParameterExpression row,
        ReadOnlySpan<object?> values,
        bool after,
        bool inclusive,
        long? anchorOrdinal
    )
    {
        Expression boundary = Expression.Constant(false);
        Expression prefix = Expression.Constant(true);
        var columns = Tables.SortColumns;

        // WHY: Lexicographic SQL preserves native collation and converter behavior without CLR comparisons.
        for (var component = 0; component < values.Length; component++)
        {
            var property = Property(columns[component]);
            var value = GraphRelationalProjection.Property(row, property);
            var supplied = GraphRelationalProjection.Parameter(values[component], property.ClrType);
            var compared = Compare(value, supplied, values[component] is null, after);
            boundary = Expression.OrElse(boundary, Expression.AndAlso(prefix, compared));
            prefix = Expression.AndAlso(prefix, Expression.Equal(value, supplied));
        }

        if (anchorOrdinal is { } ordinal)
        {
            var storedOrdinal = GraphRelationalProjection.Property(row, Property("Ordinal"));
            var suppliedOrdinal = GraphRelationalProjection.Parameter(ordinal, typeof(long));
            var tie = after
                ? Expression.GreaterThan(storedOrdinal, suppliedOrdinal)
                : Expression.LessThan(storedOrdinal, suppliedOrdinal);

            return Expression.OrElse(boundary, Expression.AndAlso(prefix, tie));
        }

        return inclusive
            ? Expression.OrElse(boundary, prefix)
            : boundary;
    }

    private Expression Compare(
        Expression value,
        Expression supplied,
        bool nullBoundary,
        bool after
    )
    {
        var nullable = !value.Type.IsValueType || Nullable.GetUnderlyingType(value.Type) is not null;
        var nullsFirst = _binding.Descriptor.NullOrder is GraphNodeIndexNullOrder.First;
        Expression nullValue = nullable
            ? Expression.Equal(value, Expression.Constant(null, value.Type))
            : Expression.Constant(false);

        if (nullBoundary)
        {
            return after == nullsFirst
                ? Expression.Not(nullValue)
                : Expression.Constant(false);
        }

        var greater = after != _binding.Descriptor.Descending;
        var marker = (greater
            ? GraphNodeIndexComparisonMarkers.GreaterThan
            : GraphNodeIndexComparisonMarkers.LessThan).MakeGenericMethod(value.Type);

        // WHY: Keep the column on the left so the shared translator applies its exact converter mapping to the value.
        var comparison = Expression.Call(marker, value, supplied);

        if (!nullable)
        {
            return comparison;
        }

        var nonnull = Expression.AndAlso(Expression.Not(nullValue), comparison);

        return after == nullsFirst
            ? nonnull
            : Expression.OrElse(nullValue, nonnull);
    }

    private IProperty Property(
        string name
    ) => _binding
            .Host
            .Context
            .Model
            .FindEntityType(Tables.NodeEntityName)
            ?.FindProperty(name)
        ?? throw new GraphMappingException("The ordered index storage coordinate is missing.");
}

/// <summary>Shares the same non-generic native marker metadata across every closed index facade.</summary>
internal static class GraphNodeIndexComparisonMarkers
{
    internal static readonly MethodInfo GreaterThan = typeof(GraphPagingQuery).GetMethod(
            nameof(GraphPagingQuery.NativeGreaterThan),
            BindingFlags.Static | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("The qualified native comparison marker is missing.");

    internal static readonly MethodInfo LessThan = typeof(GraphPagingQuery).GetMethod(
            "NativeLessThan",
            BindingFlags.Static | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("The qualified native comparison marker is missing.");
}
