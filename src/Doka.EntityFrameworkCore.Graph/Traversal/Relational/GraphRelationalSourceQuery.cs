namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Builds bounded native EF queries from real typed or shared Host populations.</summary>
internal static class GraphRelationalSourceQuery
{
    private static readonly ConditionalWeakTable<IEntityType, RootFactory> s_roots = new();
    private static readonly MethodInfo s_whereMethod = QueryMethod(nameof(Queryable.Where), 1);
    private static readonly MethodInfo s_selectMethod = QueryMethod(nameof(Queryable.Select), 2);

    /// <summary>Creates a detached root without materializing an entity or transferring Host lifetime.</summary>
    internal static IQueryable Root(
        DbContext context,
        IEntityType metadata
    ) => s_roots
        .GetValue(metadata, static entity => new RootFactory(entity))
        .Create(context);

    /// <summary>Preserves native scope and every explicitly declared source-membership condition.</summary>
    internal static IQueryable Root(
        DbContext context,
        GraphSourceDescriptor source,
        GraphInstanceKey graphKey,
        GraphRelationalNativeGraphDomains? domains = null
    )
    {
        var root = Root(context, source.Metadata);
        var row = Expression.Parameter(root.ElementType, "graphSource");
        var predicate = true switch
        {
            _ when GraphRelationalNativeGraphDomains.Needs(source) => GraphRelationalNativeGraphDomains.ScopePredicate(
                source,
                row,
                graphKey,
                domains),
            _ when source.GraphKey is { } key => GraphRelationalProjection.EqualComponents(
                key,
                row,
                graphKey.Split(key)),
            _ => Expression.Constant(true),
        };

        // WHY: Keep ordered index access to apply source filters in their stored role order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < source.Roles.Count; index++)
        {
            if (source.Roles[index] is { Kind: GraphRoleKind.SourceFilter, Expression: { } filter })
            {
                predicate = Expression.AndAlso(predicate, GraphRelationalProjection.Apply(filter, row));
            }
        }

        return Where(root, Expression.Lambda(predicate, row));
    }

    /// <summary>Requires native predicate translation instead of evaluating a final client projection.</summary>
    internal static IQueryable Where(
        IQueryable source,
        LambdaExpression predicate
    ) => source.Provider.CreateQuery(
        Expression.Call(
            s_whereMethod.MakeGenericMethod(source.ElementType),
            source.Expression,
            Expression.Quote(predicate)));

    /// <summary>Projects mapped scalars and explicit detached construction through the native EF provider.</summary>
    internal static IQueryable<T> Select<T>(
        IQueryable source,
        LambdaExpression projection
    ) => source.Provider.CreateQuery<T>(
        Expression.Call(
            s_selectMethod.MakeGenericMethod(source.ElementType, typeof(T)),
            source.Expression,
            Expression.Quote(projection)));

    /// <summary>Creates a correlated native existence condition.</summary>
    internal static Expression Any(
        IQueryable source,
        LambdaExpression? predicate = null
    ) => predicate is null
        ? Expression.Call(typeof(Queryable), nameof(Queryable.Any), [source.ElementType], source.Expression)
        : Expression.Call(
            typeof(Queryable),
            nameof(Queryable.Any),
            [source.ElementType],
            source.Expression,
            Expression.Quote(predicate));

    /// <summary>Reads one mapped coordinate from a correlated native population.</summary>
    internal static Expression First(
        IQueryable source,
        LambdaExpression projection
    )
    {
        var selected = Expression.Call(
            s_selectMethod.MakeGenericMethod(source.ElementType, projection.ReturnType),
            source.Expression,
            Expression.Quote(projection));

        return Expression.Call(typeof(Queryable), nameof(Queryable.FirstOrDefault), [projection.ReturnType], selected);
    }

    /// <summary>Requires the complete mapped physical key for stable candidate attribution.</summary>
    internal static IReadOnlyList<IProperty> Locator(
        GraphSourceDescriptor source
    ) => source.Metadata.FindPrimaryKey()
            ?.Properties
        ?? source
            .Metadata
            .GetKeys()
            .FirstOrDefault()
            ?.Properties
        ?? throw new GraphQueryException(
            GraphQueryFailureReason.UnsupportedCombination,
            "A bounded graph source requires a complete mapped physical locator.");

    /// <summary>Orders complete native physical keys without invoking a managed comparer.</summary>
    internal static IQueryable Ordered(
        IQueryable source,
        IReadOnlyList<IProperty> locator
    )
    {
        for (var index = 0; index < locator.Count; index++)
        {
            var row = Expression.Parameter(source.ElementType, "orderedGraphRow");
            var property = GraphRelationalProjection.Property(row, locator[index]);
            source = source.Provider.CreateQuery(
                Expression.Call(
                    typeof(Queryable),
                    index == 0
                        ? nameof(Queryable.OrderBy)
                        : nameof(Queryable.ThenBy),
                    [source.ElementType, property.Type],
                    source.Expression,
                    Expression.Quote(Expression.Lambda(property, row))));
        }

        return source;
    }

    /// <summary>Constrains a second projection to already charged original rows using native key equality.</summary>
    internal static IQueryable Addresses(
        IQueryable source,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<GraphRelationalCandidate> candidates
    )
    {
        var row = Expression.Parameter(source.ElementType, "addressedGraphRow");
        Expression condition = Expression.Constant(false);

        // WHY: Compose admitted locator alternatives by index in their existing left-associated expression shape.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < candidates.Count; index++)
        {
            condition = Expression.OrElse(condition, Address(row, locator, candidates[index].Locator));
        }

        return Where(source, Expression.Lambda(condition, row));
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Matches one complete physical key without reducing it to a string or CLR hash.</summary>
    internal static Expression Address(
        Expression row,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<object?> values
    )
    {
        if (locator.Count != values.Count)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "An original address requires every mapped physical coordinate.");
        }

        Expression condition = Expression.Constant(true);

        for (var index = 0; index < locator.Count; index++)
        {
            condition = Expression.AndAlso(
                condition,
                GraphRelationalProjection.Equal(
                    GraphRelationalProjection.Property(row, locator[index]),
                    GraphRelationalProjection.Parameter(values[index], locator[index].ClrType)));
        }

        return condition;
    }

    private static MethodInfo QueryMethod(
        string name,
        int genericCount
    ) => typeof(Queryable)
        .GetMethods()
        .Single(method => method.Name == name
            && method.IsGenericMethodDefinition
            && method.GetGenericArguments()
                .Length
            == genericCount
            && method.GetParameters()
                .Length
            == 2
            && method
                .GetParameters()[1].ParameterType
                .IsGenericType
            && method
                .GetParameters()[1]
                .ParameterType
                .GetGenericArguments()[0].IsGenericType
            && method
                .GetParameters()[1]
                .ParameterType
                .GetGenericArguments()[0]
                .GetGenericArguments()
                .Length
            == 2);

    private sealed class RootFactory
    {
        internal RootFactory(
            IEntityType metadata
        )
        {
            var context = Expression.Parameter(typeof(DbContext), "context");
            var method = typeof(DbContext)
                .GetMethods()
                .Single(candidate => candidate is { Name: nameof(DbContext.Set), IsGenericMethodDefinition: true }
                    && candidate.GetParameters()
                        .Length
                    == (metadata.HasSharedClrType
                        ? 1
                        : 0))
                .MakeGenericMethod(metadata.ClrType);

            var set = metadata.HasSharedClrType
                ? Expression.Call(context, method, Expression.Constant(metadata.Name))
                : Expression.Call(context, method);

            Expression root = Expression.Call(
                typeof(EntityFrameworkQueryableExtensions),
                nameof(EntityFrameworkQueryableExtensions.AsNoTracking),
                [metadata.ClrType],
                set);

            root = Expression.Call(
                typeof(EntityFrameworkQueryableExtensions),
                nameof(EntityFrameworkQueryableExtensions.IgnoreAutoIncludes),
                [metadata.ClrType],
                root);

            Create = Expression
                .Lambda<Func<DbContext, IQueryable>>(root, context)
                .Compile();
        }

        internal Func<DbContext, IQueryable> Create { get; }
    }
}

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Retains only a complete physical locator for one charged native candidate.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record GraphRelationalCandidate(object?[] Locator);
