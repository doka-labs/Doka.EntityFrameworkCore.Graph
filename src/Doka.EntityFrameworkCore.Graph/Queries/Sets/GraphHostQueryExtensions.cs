namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Composes Host results with a graph relation under the graph terminal's native read ownership.</summary>
[PublicAPI]
public static class GraphHostQueryExtensions
{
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
