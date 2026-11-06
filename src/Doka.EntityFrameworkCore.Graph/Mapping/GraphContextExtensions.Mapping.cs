namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Declares graph roles over the host's existing EF model.</summary>
public static partial class GraphContextExtensions
{
    /// <summary>Records typed graph configuration for qualification when EF finalizes this model.</summary>
    /// <typeparam name="TGraph">The graph access definition type, independent of host entity inheritance.</typeparam>
    /// <param name="model">
    /// The host model whose existing entities, properties and relationships supply graph roles.
    /// </param>
    /// <param name="configure">The explicit graph definition callback.</param>
    /// <returns>The same host model builder.</returns>
    /// <remarks>
    /// Repeated calls merge one source per role and entity type. Equivalent assignments are idempotent;
    /// contradictory roles throw. A failed callback leaves the previously retained declaration intact.
    /// This method creates no host entity, property or database object and performs no data IO.
    /// </remarks>
    public static ModelBuilder HasGraph<TGraph>(
        this ModelBuilder model,
        Action<GraphModelBuilder<TGraph>> configure
    )
        where TGraph : GraphAccess
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(configure);
        var previous = GraphDeclarationStore
            .Get(model.Model)
            .FirstOrDefault(item => item.AccessType == typeof(TGraph));

        var declaration = previous?.Clone() ?? new GraphDefinitionDeclaration(typeof(TGraph));
        configure(new GraphModelBuilder<TGraph>(declaration));
        GraphDeclarationStore.Set(model.Model, declaration);

        return model;
    }
}
