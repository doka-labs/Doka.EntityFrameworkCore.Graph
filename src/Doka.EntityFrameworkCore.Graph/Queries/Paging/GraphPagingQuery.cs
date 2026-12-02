namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Derives relational page boundaries from the exact expressions used for ordering.</summary>
internal static class GraphPagingQuery
{
    internal const string LongOffsetTag = "doka-graph-long-offset-1";

    internal static IQueryable Apply(
        IQueryable query,
        IReadOnlyList<GraphQueryOrder> order,
        GraphPageRequest request,
        GraphPagePosition? position,
        bool supportsLongOffset
    )
    {
        if (order.Count == 0)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "This result relation has no qualified unique page order.");
        }

        var backward = request is GraphPageRequest.Seek { Direction: SeekDirection.Backward };

        if (position is not null)
        {
            query = ApplyBoundary(query, order, position.Values, backward);
        }

        var selectedOrder = backward
            ? order
                .Select(term => term with { Descending = !term.Descending })
                .ToArray()
            : order;

        query = GraphQueryRelation.ApplyOrder(query, selectedOrder);

        if (request is GraphPageRequest.Offset { Skip: > 0 } offset)
        {
            query = ApplyOffset(query, offset.Skip, supportsLongOffset);
        }

        return query.Provider.CreateQuery(
            Expression.Call(
                typeof(Queryable),
                nameof(Queryable.Take),
                [query.ElementType],
                query.Expression,
                Expression.Constant(request.Take)));
    }

    /// <summary>Applies the same native offset marker to pages and qualified reference producer cursors.</summary>
    internal static IQueryable ApplyOffset(
        IQueryable query,
        long skip,
        bool supportsLongOffset
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);

        if (skip == 0)
        {
            return query;
        }

        Expression value = Expression.Constant((int)Math.Min(skip, int.MaxValue));

        if (skip > int.MaxValue)
        {
            if (!supportsLongOffset)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The configured provider has no active native long-offset adapter.");
            }

            query = ApplyTag(query, LongOffsetTag);
            var marker = typeof(GraphPagingQuery).GetMethod(
                nameof(NativeOffset),
                BindingFlags.Static | BindingFlags.NonPublic)!;

            var offset = new GraphPageRequest.Offset(skip, 0);
            value = Expression.Call(marker, Expression.Property(Expression.Constant(offset), nameof(offset.Skip)));
        }

        return query.Provider.CreateQuery(
            Expression.Call(
                typeof(Queryable),
                nameof(Queryable.Skip),
                [query.ElementType],
                query.Expression,
                value));
    }

    private static IQueryable ApplyTag(
        IQueryable query,
        string tag
    )
    {
        var method = typeof(EntityFrameworkQueryableExtensions)
            .GetMethods()
            .Single(candidate => candidate.Name == nameof(EntityFrameworkQueryableExtensions.TagWith)
                && candidate.GetParameters()
                    .Length
                == 2);

        return query.Provider.CreateQuery(
            Expression.Call(
                method.MakeGenericMethod(query.ElementType),
                query.Expression,
                Expression.Constant(tag)));
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private static IQueryable ApplyBoundary(
        IQueryable query,
        IReadOnlyList<GraphQueryOrder> order,
        object?[] values,
        bool backward
    )
    {
        if (order.Count != values.Length)
        {
            throw new FormatException("The position does not have the effective order's component count.");
        }

        var row = Expression.Parameter(query.ElementType, "pageRow");
        Expression boundary = Expression.Constant(false);
        Expression prefix = Expression.Constant(true);

        for (var index = 0; index < order.Count; index++)
        {
            var term = order[index];
            var key = GraphQueryExpression.Replace(term.Key.Body, term.Key.Parameters[0], row);
            var stored = values[index];
            var providerType = term.PositionConverter?.ProviderClrType ?? term.Key.ReturnType;
            providerType = Nullable.GetUnderlyingType(providerType) ?? providerType;
            _ = GraphScalarValueCodec.TypeTag(providerType);

            if (stored is not null
                && stored.GetType() != providerType)
            {
                throw new FormatException("A stored position component has the wrong declared primitive type.");
            }

            var value = term.PositionConverter is { } converter
                ? converter.ConvertFromProvider(stored)
                : stored;

            var nullable = Nullable.GetUnderlyingType(key.Type);
            var scalarType = nullable ?? key.Type;

            if (value is not null
                && value.GetType() != scalarType)
            {
                throw new FormatException("A position component does not match the effective order's scalar type.");
            }

            if (value is null
                && key.Type.IsValueType
                && nullable is null)
            {
                throw new FormatException("A non-nullable order component cannot have a null position value.");
            }

            Expression constant = true switch
            {
                _ when value is null => Expression.Constant(null, key.Type),
                _ when nullable is null => Expression.Constant(value, key.Type),
                _ => Expression.Convert(Expression.Constant(value, scalarType), key.Type),
            };

            var greater = term.Descending == backward;
            var comparison = Compare(key, constant, value is null, greater, term.AscendingNullsFirst);
            boundary = Expression.OrElse(boundary, Expression.AndAlso(prefix, comparison));
            prefix = Expression.AndAlso(prefix, Expression.Equal(key, constant));
        }

        return query.Provider.CreateQuery(
            Expression.Call(
                typeof(Queryable),
                nameof(Queryable.Where),
                [query.ElementType],
                query.Expression,
                Expression.Quote(Expression.Lambda(boundary, row))));
    }

    private static Expression Compare(
        Expression key,
        Expression value,
        bool nullBoundary,
        bool greater,
        bool ascendingNullsFirst
    )
    {
        var canBeNull = !key.Type.IsValueType || Nullable.GetUnderlyingType(key.Type) is not null;
        var nullKey = canBeNull
            ? Expression.Equal(key, Expression.Constant(null, key.Type))
            : (Expression)Expression.Constant(false);

        if (nullBoundary)
        {
            return greater == ascendingNullsFirst
                ? Expression.Not(nullKey)
                : Expression.Constant(false);
        }

        var type = Nullable.GetUnderlyingType(key.Type) ?? key.Type;
        Expression comparison;

        if (type == typeof(string))
        {
            comparison = Expression.Call(typeof(string), nameof(string.Compare), null, key, value);
            comparison = greater
                ? Expression.GreaterThan(comparison, Expression.Constant(0))
                : Expression.LessThan(comparison, Expression.Constant(0));
        }
        else
        {
            var operation = greater
                ? ExpressionType.GreaterThan
                : ExpressionType.LessThan;

            try
            {
                comparison = Expression.MakeBinary(operation, key, value);
            }
            catch (InvalidOperationException)
            {
                // WHY: The provider must translate native scalar ordering; this marker never runs as a CLR comparer.
                var name = greater
                    ? nameof(NativeGreaterThan)
                    : nameof(NativeLessThan);

                var method = typeof(GraphPagingQuery).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!
                    .MakeGenericMethod(key.Type);

                comparison = Expression.Call(method, key, value);
            }
        }

        if (!canBeNull)
        {
            return comparison;
        }

        var nonNullComparison = Expression.AndAlso(Expression.Not(nullKey), comparison);

        return greater == ascendingNullsFirst
            ? nonNullComparison
            : Expression.OrElse(nullKey, comparison);
    }

    [UsedImplicitly]
    internal static int NativeOffset(
        long value
    ) => throw new InvalidOperationException("Native long page offset cannot be evaluated in the client process.");

    /// <summary>Marks a native page or frontier comparison that must never execute in the client process.</summary>
    [UsedImplicitly]
    internal static bool NativeGreaterThan<T>(
        T left,
        T right
    ) => throw new InvalidOperationException("Native page comparison cannot be evaluated in the client process.");

    /// <summary>Retains both ordered operands in a reflected native-comparison expression marker.</summary>
    /// <remarks>The marker is selected by name and closed scalar type; client execution is prohibited.</remarks>

    // WHY: The SQL translator consumes both reflected operands; this marker must reject client execution.
    [UsedImplicitly]
    private static bool NativeLessThan<T>(

        // WHY: The SQL translator consumes this reflected left operand; client execution is rejected.
        // ReSharper disable once UnusedParameter.Local
        T left,

        // WHY: The SQL translator consumes this reflected right operand; client execution is rejected.
        // ReSharper disable once UnusedParameter.Local
        T right
    ) => throw new InvalidOperationException("Native page comparison cannot be evaluated in the client process.");
}
