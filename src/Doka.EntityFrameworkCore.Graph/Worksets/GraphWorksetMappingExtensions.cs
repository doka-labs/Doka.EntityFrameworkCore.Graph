namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Opts a graph mapping into migration-managed operation workspaces.</summary>
[PublicAPI]
public static class GraphWorksetMappingExtensions
{
    /// <summary>Uses migration-managed node, operation-result and consumed observed-principal workspaces.</summary>
    /// <typeparam name="TGraph">The graph access definition.</typeparam>
    /// <param name="builder">The graph mapping being configured.</param>
    /// <param name="tablePrefix">The prefix for node, result and finite observed owner/source suffixes.</param>
    /// <param name="schema">The optional native schema for these explicitly installed tables.</param>
    /// <returns>The mapping builder for further declarations.</returns>
    /// <remarks>The host must provide one compatible transaction through operation cleanup.</remarks>
    public static GraphModelBuilder<TGraph> UseInstalledWorksets<TGraph>(
        this GraphModelBuilder<TGraph> builder,
        string tablePrefix,
        string? schema = null
    )
        where TGraph : GraphAccess
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(tablePrefix);

        if (schema is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        }

        builder.Declaration.Workset = GraphDeclarationMerge.Select(
            builder.Declaration.Workset,
            new GraphWorksetDeclaration(tablePrefix, schema),
            "InstalledWorksets");

        return builder;
    }
}
