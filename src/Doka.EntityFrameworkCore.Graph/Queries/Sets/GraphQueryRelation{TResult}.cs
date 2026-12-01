namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Keeps hidden native identity/order columns alongside an explicitly selected output shape.</summary>
internal abstract class GraphQueryRelation<TResult>
{
    internal abstract IQueryable Raw { get; }
    internal abstract bool HasStableIdentity { get; }
    internal virtual bool AscendingNullsFirst => true;
    internal abstract LambdaExpression Selector { get; }
    internal abstract IReadOnlyList<GraphQueryOrder> RawOrder { get; }
    internal abstract IReadOnlyList<GraphQueryOrder> IdentityOrder { get; }
    internal abstract IQueryable<TResult> Query { get; }

    internal abstract GraphQueryRelation<TResult> WithRaw(
        IQueryable raw,
        IReadOnlyList<GraphQueryOrder>? order = null
    );

    internal abstract GraphQueryRelation<TResult> Where(
        Expression<Func<TResult, bool>> predicate
    );

    internal abstract GraphQueryRelation<T> Select<T>(
        Expression<Func<TResult, T>> selector
    );

    internal abstract GraphQueryRelation<TResult> Order(
        LambdaExpression key,
        bool descending,
        bool append
    );

    internal abstract GraphQueryRelation<T> Join<TInner, TKey, T>(
        IQueryable<TInner> source,
        Expression<Func<TResult, TKey>> outerKey,
        Expression<Func<TInner, TKey>> innerKey,
        Expression<Func<TResult, TInner, T>> selector
    );

    internal abstract GraphQueryRelation<TResult> WhereExists<T>(
        GraphQueryRelation<T> inner,
        Expression<Func<TResult, T, bool>> predicate
    );

    internal abstract Expression Exists(
        Expression outer,
        ParameterExpression outerParameter,
        LambdaExpression predicate
    );

    internal abstract IAsyncEnumerable<GraphQueryPageRow<TResult>> ReadPageRowsAsync(
        IQueryable raw,
        IReadOnlyList<GraphQueryOrder> order,
        CancellationToken cancellationToken
    );
}
