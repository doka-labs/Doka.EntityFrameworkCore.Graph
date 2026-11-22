namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Assigns private proof storage to existing graph role owners.</summary>
/// <remarks>
/// The callbacks record private storage declarations for final model qualification. They do not
/// initialize, read or write proof data; migrations and protected initialization remain separate.
/// </remarks>
[PublicAPI]
public static class GraphPrivateProofExtensions
{
    /// <summary>Configures private proof components for a graph source or its declared auxiliary rows.</summary>
    /// <typeparam name="TSelf">The existing typed role builder retained by the call.</typeparam>
    /// <typeparam name="TEntity">The existing mapped host entity for this source.</typeparam>
    /// <param name="source">The owner of the graph role whose missing proof components are selected.</param>
    /// <param name="configure">The explicit private proof and table configuration.</param>
    /// <returns>The same typed source builder.</returns>
    /// <remarks>
    /// Native address components come from the qualified graph and source roles.
    /// Window, recurrence and duration-section proofs identify each actual row by its complete
    /// physical primary key. Their graph domain follows the declared source and owner chain,
    /// including inherited scope without adding graph columns to the Host entity.
    /// Host version plus private incarnation may be composed when their complete
    /// protection is qualified. No private rows are required for unrelated roles.
    /// Existing data requires protected initialization before dependent conditional
    /// operations, and all relevant writers must preserve the declared proof scope.
    /// Graph-managed components do not by themselves establish participation of every Host writer.
    /// </remarks>
    public static TSelf PrivateProofs<TSelf, TEntity>(
        this GraphSourceBuilder<TSelf, TEntity> source,
        Action<GraphPrivateProofBuilder> configure
    )
        where TSelf : GraphSourceBuilder<TSelf, TEntity>
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(configure);
        var declaration = source.Source.PrivateProofs?.Clone() ?? new GraphPrivateProofDeclaration();
        configure(new GraphPrivateProofBuilder(declaration));
        source.Source.PrivateProofs = declaration;

        return (TSelf)source;
    }

    /// <summary>Configures private instance proofs without requiring an instance host entity.</summary>
    /// <typeparam name="TGraph">The existing typed graph definition.</typeparam>
    /// <param name="graph">The owner of the configured graph instance identity.</param>
    /// <param name="configure">The explicit private instance proof and table configuration.</param>
    /// <returns>The same graph model builder.</returns>
    /// <remarks>
    /// A fixed instance can use this mapping without introducing a registry entity.
    /// Qualification checks the full instance identity and any conflicting mapped
    /// instance proofs. Schema migration and protected existing-data initialization
    /// are separate from this callback; ordinary version reads never create metadata.
    /// </remarks>
    public static GraphModelBuilder<TGraph> PrivateInstanceProofs<TGraph>(
        this GraphModelBuilder<TGraph> graph,
        Action<GraphPrivateProofBuilder> configure
    )
        where TGraph : GraphAccess
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(configure);
        var declaration = graph.Declaration.PrivateInstanceProofs?.Clone() ?? new GraphPrivateProofDeclaration();
        configure(new GraphPrivateProofBuilder(declaration));
        graph.Declaration.PrivateInstanceProofs = declaration;

        return graph;
    }
}
