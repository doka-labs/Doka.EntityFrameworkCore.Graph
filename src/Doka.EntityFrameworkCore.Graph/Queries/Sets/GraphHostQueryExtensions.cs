namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Composes Host results with a graph relation under the graph terminal's native read ownership.</summary>
[PublicAPI]
public static class GraphHostQueryExtensions
{
    /// <summary>Composes a Host query with an exact graph relation in one EF Core output query.</summary>
    /// <typeparam name="THost">The Host row shape.</typeparam>
    /// <typeparam name="TGraph">The graph projection used by the Host query.</typeparam>
    /// <typeparam name="TResult">The composed row shape.</typeparam>
    /// <param name="source">The Host source from the graph's borrowed context.</param>
    /// <param name="graph">The graph source, projected to native columns before composition.</param>
    /// <param name="compose">An EF Core query expression over the Host and graph sources, in that order.</param>
    /// <returns>A deferred query whose terminal owns both the graph workspace and the final reader.</returns>
    /// <remarks>
    /// Project graph reference keys to scalar properties before joining. Supply a total order inside
    /// <paramref name="compose" /> when paging. An arbitrary join need not preserve graph row identity.
    /// The graph relation is prepared under its normal execution budgets before EF evaluates the output query.
    /// MySQL requires installed worksets when the expression uses its graph input more than once.
    /// </remarks>
    public static GraphQuery<TResult> ComposeGraph<THost, TGraph, TResult>(
        this IQueryable<THost> source,
        GraphQuery<TGraph> graph,
        Expression<Func<IQueryable<THost>, IQueryable<TGraph>, IQueryable<TResult>>> compose
    )
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(compose);
        var plan = graph.Plan.WithHost(source);

        if (GraphHostComposition.CountGraphReferences(source.Expression, compose) > 1)
        {
            plan.RequireRepeatedReferences();
        }

        GraphQueryRelation<TResult> Compose(
            GraphQueryRelation<TGraph> relation
        )
        {
            // WHY: Substitute the two SQL roots without invoking a Host callback that could retain
            // a temporary table after its read owner closes. The final plan still checks dependencies.
            var body = ReplacingExpressionVisitor.Replace(
                compose.Parameters,
                [source.Expression, relation.Query.Expression],
                compose.Body);

            var query = source.Provider.CreateQuery<TResult>(body);

            // WHY: A join or grouping may duplicate or collapse graph identities. Never carry the
            // original ordering or seek identity across the arbitrary Host projection.
            return GraphQueryRelation.Create(query, row => row, ascendingNullsFirst: relation.AscendingNullsFirst);
        }

        return new GraphQuery<TResult>(plan.Map(Compose, Expression.Lambda(source.Expression), compose));
    }

    /// <summary>Filters a Host query by existence in a compatible native graph result relation.</summary>
    /// <typeparam name="THost">The Host result shape.</typeparam>
    /// <typeparam name="TGraph">The graph result shape.</typeparam>
    /// <param name="source">The Host source from the same borrowed context.</param>
    /// <param name="graph">The graph relation providing the terminal read lifetime.</param>
    /// <param name="predicate">The native correlated condition.</param>
    /// <returns>A graph-owned result pipeline with Host output.</returns>
    public static GraphQuery<THost> GraphWhereExists<THost, TGraph>(
        this IQueryable<THost> source,
        GraphQuery<TGraph> graph,
        Expression<Func<THost, TGraph, bool>> predicate
    )
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(predicate);
        graph.Plan.RequireHost(source);

        return new GraphQuery<THost>(graph.Plan.ComposeHostExistence(source, predicate));
    }
}
