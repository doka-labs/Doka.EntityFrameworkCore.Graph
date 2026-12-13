namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphSourceQuery
{
    private static readonly MethodInfo s_whereMethod = QueryMethod(nameof(Queryable.Where), 1, 2);

    private static readonly MethodInfo s_selectMethod = QueryMethod(nameof(Queryable.Select), 2, 2);
    private static readonly MethodInfo s_orderByMethod = QueryMethod(nameof(Queryable.OrderBy), 2, 2);
    private static readonly MethodInfo s_thenByMethod = QueryMethod(nameof(Queryable.ThenBy), 2, 2);

    internal static IQueryable Where(
        IQueryable source,
        LambdaExpression predicate
    ) => source.Provider.CreateQuery(
        Expression.Call(
            s_whereMethod.MakeGenericMethod(source.ElementType),
            source.Expression,
            Expression.Quote(predicate)));

    internal static IQueryable<T> Select<T>(
        IQueryable source,
        LambdaExpression selector
    ) => source.Provider.CreateQuery<T>(
        Expression.Call(
            s_selectMethod.MakeGenericMethod(source.ElementType, typeof(T)),
            source.Expression,
            Expression.Quote(selector)));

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

    internal static Expression First(
        IQueryable source,
        LambdaExpression selector
    )
    {
        var selected = Expression.Call(
            s_selectMethod.MakeGenericMethod(source.ElementType, selector.ReturnType),
            source.Expression,
            Expression.Quote(selector));

        return Expression.Call(typeof(Queryable), nameof(Queryable.FirstOrDefault), [selector.ReturnType], selected);
    }

    internal static IQueryable Ordered(
        IQueryable source,
        IReadOnlyList<IProperty> locator
    )
    {
        for (var index = 0; index < locator.Count; index++)
        {
            var row = Expression.Parameter(source.ElementType, "ordered");
            var property = MySqlGraphProjection.Property(row, locator[index]);
            var selector = Expression.Lambda(property, row);
            source = source.Provider.CreateQuery(
                Expression.Call(
                    (index == 0
                        ? s_orderByMethod
                        : s_thenByMethod)
                    .MakeGenericMethod(source.ElementType, property.Type),
                    source.Expression,
                    Expression.Quote(selector)));
        }

        return source;
    }

    /// <summary>Orders a bounded native page by its already validated operational correspondence.</summary>
    internal static IQueryable Ordered(
        IQueryable source,
        LambdaExpression selector
    ) => source.Provider.CreateQuery(
        Expression.Call(
            s_orderByMethod.MakeGenericMethod(source.ElementType, selector.ReturnType),
            source.Expression,
            Expression.Quote(selector)));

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
            "The graph source needs a complete mapped physical locator for bounded stable reading.");

    /// <summary>
    /// Matches an owned bounded address batch using native property predicates, without public key encoding.
    /// </summary>
    internal static IQueryable Addresses(
        IQueryable source,
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<MySqlGraphCandidate> candidates
    )
    {
        var row = Expression.Parameter(source.ElementType, "original");
        Expression predicate = Expression.Constant(false);

        // WHY: Addresses folds candidates operands into the native expression tree in their current order.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var candidateIndex = 0; candidateIndex < candidates.Count; candidateIndex++)
        {
            predicate = Expression.OrElse(predicate, Address(row, properties, candidates[candidateIndex]));
        }

        return Where(source, Expression.Lambda(predicate, row));
    }

    /// <summary>Matches one complete native physical address through its actual mapped scalar properties.</summary>
    internal static Expression Address(
        Expression row,
        IReadOnlyList<IProperty> properties,
        MySqlGraphCandidate candidate
    )
    {
        Expression match = Expression.Constant(true);

        for (var component = 0; component < properties.Count; component++)
        {
            match = Expression.AndAlso(
                match,
                MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Property(row, properties[component]),
                    MySqlGraphProjection.Parameter(candidate.Locator[component], properties[component].ClrType)));
        }

        return match;
    }

    private static MethodInfo QueryMethod(
        string name,
        int genericCount,
        int delegateArguments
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
            == delegateArguments);

    /// <summary>Owns a typed client projection bound to an actual native page witness.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private readonly struct Scalar<T>
    {
        /// <summary>Checks source correspondence before exposing a literal or mapped model scalar.</summary>
        /// <remarks>The typed projector reflects this constructor before emitting its row-bound creation.</remarks>

        // WHY: PerRow reflects this exact public constructor when emitting the typed scalar expression.
        // ReSharper disable once UnusedMember.Local
        public Scalar(
            int ordinal,
            T value
        )
        {
            if (ordinal < 0)
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "A native scalar projection has no actual current page witness.");
            }

            Value = value;
        }

        /// <summary>Gets the typed value after its actual EF mapping or client declaration construction.</summary>
        public T Value { get; }
    }
}
