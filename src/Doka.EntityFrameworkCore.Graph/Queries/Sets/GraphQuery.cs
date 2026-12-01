namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Describes a native result pipeline independently of traversal admission.</summary>
/// <typeparam name="TResult">The explicitly selected result shape.</typeparam>
/// <remarks>
/// Descriptions borrow the original context rental. Exact terminals report exhaustion as a failure.
/// Captured values, contextual getters and database functions in result filters, projections,
/// order and join conditions must remain stable until the logical terminal completes, including
/// its count/page commands and stream consumer pauses. Expressions retain ordinary EF evaluation;
/// Graph does not snapshot their dependencies. Separate executions use current values.
/// </remarks>
[PublicAPI]
public partial class GraphQuery<TResult>
{
    internal GraphQuery(
        GraphQueryPlan<TResult> plan
    )
    {
        Plan = plan;
    }

    internal GraphQueryPlan<TResult> Plan { get; }

    internal static LambdaExpression Marker(
        string value
    ) => Expression.Lambda(Expression.Constant(value));

    internal ValueTask<GraphQueryRelation<TResult>> OpenAsync(
        GraphQueryReadContext context,
        CancellationToken cancellationToken
    ) => Plan.OpenAsync(context, cancellationToken);

    /// <summary>Adds a native output condition without excluding intermediate traversal nodes.</summary>
    /// <param name="predicate">The expression translated against the output columns.</param>
    /// <returns>A new immutable result description.</returns>
    public virtual GraphQuery<TResult> Where(
        Expression<Func<TResult, bool>> predicate
    )
    {
        ArgumentNullException.ThrowIfNull(predicate);
        Plan.Validate();

        return new GraphQuery<TResult>(
            Plan
                .Map(relation => relation.Where(predicate), Marker("Where"), predicate)
                .WithExistential(Plan.Existential?.Where(predicate)));
    }

    /// <summary>Selects output columns without requiring Host entity materialization.</summary>
    /// <typeparam name="TProjection">The selected shape.</typeparam>
    /// <param name="selector">The native projection.</param>
    /// <returns>A new immutable projected query.</returns>
    public GraphQuery<TProjection> Select<TProjection>(
        Expression<Func<TResult, TProjection>> selector
    )
    {
        ArgumentNullException.ThrowIfNull(selector);
        Plan.Validate();

        return new GraphQuery<TProjection>(Plan.Map(relation => relation.Select(selector), Marker("Select"), selector));
    }

    /// <summary>Orders output ascending with native identity completion.</summary>
    /// <typeparam name="TKey">The selected order component type.</typeparam>
    /// <param name="key">The native order expression.</param>
    /// <returns>The ordered description.</returns>
    public GraphOrderedQuery<TResult> OrderBy<TKey>(
        Expression<Func<TResult, TKey>> key
    ) => Order(key, false, false);

    /// <summary>Orders output descending with native identity completion.</summary>
    /// <typeparam name="TKey">The selected order component type.</typeparam>
    /// <param name="key">The native order expression.</param>
    /// <returns>The ordered description.</returns>
    public GraphOrderedQuery<TResult> OrderByDescending<TKey>(
        Expression<Func<TResult, TKey>> key
    ) => Order(key, true, false);

    internal GraphOrderedQuery<TResult> Order(
        LambdaExpression key,
        bool descending,
        bool append
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        Plan.Validate();

        return new GraphOrderedQuery<TResult>(
            Plan.Map(
                relation => relation.Order(key, descending, append),
                Marker("Order:" + descending + ":" + append),
                key));
    }

    /// <summary>Retains output rows having a correlated matching Host row.</summary>
    /// <typeparam name="TInner">The Host query item type.</typeparam>
    /// <param name="source">A qualified query from the same context.</param>
    /// <param name="predicate">The native correlation condition.</param>
    /// <returns>The filtered description.</returns>
    public GraphQuery<TResult> WhereExists<TInner>(
        IQueryable<TInner> source,
        Expression<Func<TResult, TInner, bool>> predicate
    )
    {
        ArgumentNullException.ThrowIfNull(predicate);
        Plan.RequireHost(source);

        return new GraphQuery<TResult>(
            Plan
                .WithHost(source)
                .Map(
                    relation => relation.WhereExists(
                        GraphQueryRelation.Host(source, relation.AscendingNullsFirst),
                        predicate),
                    Expression.Lambda(source.Expression),
                    predicate));
    }

    /// <summary>Retains rows having a correlated graph result within the same native read lifetime.</summary>
    /// <typeparam name="TInner">The inner graph result shape.</typeparam>
    /// <param name="source">The compatible graph query.</param>
    /// <param name="predicate">The native correlation condition.</param>
    /// <returns>The filtered description.</returns>
    public GraphQuery<TResult> WhereExists<TInner>(
        GraphQuery<TInner> source,
        Expression<Func<TResult, TInner, bool>> predicate
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(predicate);
        Plan.RequireGraph(source.Plan);

        async ValueTask<GraphQueryRelation<TResult>> Compose(
            GraphQueryRelation<TResult> relation,
            GraphQueryReadContext context,
            CancellationToken cancellationToken
        )
        {
            var inner = source.Plan.Existential is { } candidate
                ? await candidate
                    .TryOpenAsync(predicate, context, cancellationToken)
                    .ConfigureAwait(false)
                : null;

            inner ??= await source
                .OpenAsync(context, cancellationToken)
                .ConfigureAwait(false);

            return relation.WhereExists(inner, predicate);
        }

        return new GraphQuery<TResult>(
            Plan
                .Compose(
                    Compose,
                    relation => relation.WhereExists(source.Plan.Describe(), predicate),
                    source
                        .Plan
                        .PositionExpressions
                        .Append(predicate)

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray())
                .DependOn(source.Plan));
    }

    /// <summary>Joins the result relation to a qualified Host source in SQL.</summary>
    /// <typeparam name="TInner">The Host item type.</typeparam>
    /// <typeparam name="TKey">The native join-key shape.</typeparam>
    /// <typeparam name="TProjection">The selected output shape.</typeparam>
    /// <param name="source">The Host query from the same context.</param>
    /// <param name="outerKey">The graph result key.</param>
    /// <param name="innerKey">The Host key.</param>
    /// <param name="selector">The explicit output projection.</param>
    /// <returns>The projected joined description.</returns>
    public GraphQuery<TProjection> Join<TInner, TKey, TProjection>(
        IQueryable<TInner> source,
        Expression<Func<TResult, TKey>> outerKey,
        Expression<Func<TInner, TKey>> innerKey,
        Expression<Func<TResult, TInner, TProjection>> selector
    )
    {
        ArgumentNullException.ThrowIfNull(outerKey);
        ArgumentNullException.ThrowIfNull(innerKey);
        ArgumentNullException.ThrowIfNull(selector);
        Plan.RequireHost(source);

        return new GraphQuery<TProjection>(
            Plan
                .WithHost(source)
                .Map(
                    relation => relation.Join(source, outerKey, innerKey, selector),
                    Expression.Lambda(source.Expression),
                    outerKey,
                    innerKey,
                    selector));
    }

    /// <summary>Joins an explicitly addressed Host source in SQL.</summary>
    /// <typeparam name="TInner">The Host item type.</typeparam>
    /// <typeparam name="TKey">The native join key.</typeparam>
    /// <typeparam name="TProjection">The selected output shape.</typeparam>
    /// <param name="source">The Host source.</param>
    /// <param name="outerKey">The graph result key.</param>
    /// <param name="innerKey">The Host key.</param>
    /// <param name="selector">The output projection.</param>
    /// <returns>The joined query.</returns>
    public GraphQuery<TProjection> HostJoin<TInner, TKey, TProjection>(
        IQueryable<TInner> source,
        Expression<Func<TResult, TKey>> outerKey,
        Expression<Func<TInner, TKey>> innerKey,
        Expression<Func<TResult, TInner, TProjection>> selector
    ) => Join(source, outerKey, innerKey, selector);
}
