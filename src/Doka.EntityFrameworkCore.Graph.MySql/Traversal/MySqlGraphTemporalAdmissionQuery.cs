namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Builds one MySQL scalar for both independent endpoint temporal memberships.</summary>
internal static class MySqlGraphTemporalAdmissionQuery
{
    /// <summary>Combines temporal flags with ordinary conditions from the same source populations.</summary>
    internal static Expression Combine(
        Expression temporalMask,
        Expression restrictedSource,
        Expression restrictedTarget,
        Expression unrestrictedSource,
        Expression unrestrictedTarget
    ) => Expression.Or(
        Expression.And(temporalMask, Flags(restrictedSource, restrictedTarget)),
        Flags(unrestrictedSource, unrestrictedTarget));

    /// <summary>Uses MySQL MAX flags so aliases, duplicates and self edges retain exact two-bit semantics.</summary>
    internal static Expression PairMask(
        IQueryable source,
        ParameterExpression row,
        Expression sourceMatches,
        Expression targetMatches
    )
    {
        // WHY: Restrict lookup candidates before aggregation instead of scanning every admission for each edge.
        var filtered = MySqlGraphSourceQuery.Where(
            source,
            Expression.Lambda(Expression.OrElse(sourceMatches, targetMatches), row));

        var grouped = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.GroupBy),
            [row.Type, typeof(int)],
            filtered.Expression,
            Expression.Quote(Expression.Lambda(Expression.Constant(1), row)));

        var grouping = Expression.Parameter(
            typeof(IGrouping<,>).MakeGenericType(typeof(int), row.Type),
            "endpointGroup");

        var from = Maximum(sourceMatches);
        var to = Maximum(targetMatches);
        var flags = Expression.Add(from, Expression.Multiply(Expression.Constant(2), to));
        var projected = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.Select),
            [grouping.Type, typeof(int)],
            grouped,
            Expression.Quote(Expression.Lambda(flags, grouping)));

        // WHY: An empty admission relation produces no group; FirstOrDefault supplies the all-rejected mask.
        return Expression.Call(typeof(Queryable), nameof(Queryable.FirstOrDefault), [typeof(int)], projected);

        Expression Maximum(
            Expression predicate
        ) => Expression.Call(
            typeof(Enumerable),
            nameof(Enumerable.Max),
            [row.Type],
            grouping,
            Expression.Lambda(
                Expression.Condition(
                    predicate,
                    Expression.Constant(1),
                    Expression.Constant(0)),
                row));
    }

    private static BinaryExpression Flags(
        Expression source,
        Expression target
    ) => Expression.Add(
        Expression.Condition(source, Expression.Constant(1), Expression.Constant(0)),
        Expression.Condition(target, Expression.Constant(2), Expression.Constant(0)));
}
