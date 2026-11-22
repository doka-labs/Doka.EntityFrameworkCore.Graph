namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Configures an optional persistent adjacency representation for one graph definition.</summary>
[PublicAPI]
public sealed class GraphAdjacencyBuilder
{
    internal GraphAdjacencyBuilder(
        GraphAdjacencyDeclaration declaration
    )
    {
        Declaration = declaration;
    }

    internal GraphAdjacencyDeclaration Declaration { get; private set; }

    /// <summary>Selects durable capture, activation and recovery for explicit online rebuilding.</summary>
    /// <returns>This builder.</returns>
    /// <remarks>The Host creates the additional schema through migrations and owns every phase commit.</remarks>
    public GraphAdjacencyBuilder EnableOnlineRebuild()
    {
        Declaration = Declaration with { OnlineRebuild = true };

        return this;
    }

    /// <summary>Selects migration-managed tables using the given prefix and optional schema.</summary>
    /// <param name="tablePrefix">The prefix shared by the closed adjacency table roles.</param>
    /// <param name="schema">The optional physical schema.</param>
    /// <returns>This builder.</returns>
    public GraphAdjacencyBuilder ToTables(
        string tablePrefix,
        string? schema = null
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tablePrefix);

        if (schema is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        }

        var next = Declaration with
        {
            TablePrefix = tablePrefix,
            Schema = schema,
        };

        Declaration = GraphDeclarationMerge.Select(
            Declaration.TablePrefix is null
                ? null
                : Declaration,
            next,
            "Adjacency.Tables");

        return this;
    }

    /// <summary>Selects exact compact node references while preserving public native node identity.</summary>
    /// <returns>This builder.</returns>
    /// <remarks>Ordinary reads never create missing node mappings.</remarks>
    public GraphAdjacencyBuilder CompactNodeReferences()
    {
        Declaration = Declaration with { CompactNodes = true };

        return this;
    }

    /// <summary>Selects exact compact original references while preserving logical edge identity.</summary>
    /// <returns>This builder.</returns>
    /// <remarks>The additional mapping is part of coordinated writes and protected population.</remarks>
    public GraphAdjacencyBuilder CompactOriginalReferences()
    {
        Declaration = Declaration with { CompactOriginals = true };

        return this;
    }
}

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
