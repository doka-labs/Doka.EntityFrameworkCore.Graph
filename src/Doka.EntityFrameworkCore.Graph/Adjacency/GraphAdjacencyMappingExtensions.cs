namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Publishes optional adjacency configuration atomically with the graph declaration.</summary>
[PublicAPI]
public static class GraphAdjacencyMappingExtensions
{
    /// <summary>Selects persistent adjacency and its fixed physical representation.</summary>
    /// <typeparam name="TGraph">The graph access definition.</typeparam>
    /// <param name="graph">The graph mapping builder.</param>
    /// <param name="configure">The configuration callback.</param>
    /// <returns>The graph mapping builder.</returns>
    /// <remarks>Omitting this declaration creates no persistent adjacency tables.</remarks>
    public static GraphModelBuilder<TGraph> Adjacency<TGraph>(
        this GraphModelBuilder<TGraph> graph,
        Action<GraphAdjacencyBuilder> configure
    )
        where TGraph : GraphAccess
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(configure);

        var current = graph.Declaration.Adjacency;
        var local = new GraphAdjacencyBuilder(current ?? new GraphAdjacencyDeclaration(null, null, false, false));
        configure(local);

        // WHY: Retaining the public builder after the callback cannot mutate this immutable published value.
        graph.Declaration.Adjacency = GraphDeclarationMerge.Select(current, local.Declaration, "Adjacency");

        return graph;
    }
}
