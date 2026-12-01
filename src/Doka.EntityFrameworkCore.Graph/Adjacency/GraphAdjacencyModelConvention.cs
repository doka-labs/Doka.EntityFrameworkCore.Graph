namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Creates selected typed row shells inside the existing compiler, before its single schema plan.</summary>
internal static partial class GraphAdjacencyModelConvention
{
    internal static string EntityName(
        string identity,
        GraphAdjacencyTableRole role
    ) => "Doka:Graph:Adjacency:"
        + identity.Length.ToString(CultureInfo.InvariantCulture)
        + ":"
        + identity
        + ":"
        + role;

    internal static void Apply(
        IConventionModel model,
        IReadOnlyList<GraphBoundDefinition> definitions,
        IGraphProviderModelPolicy? policy,
        bool create = true
    )
    {
        // WHY: Convention phases follow definition order, including retirement before a later definition is applied.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var definitionIndex = 0; definitionIndex < definitions.Count; definitionIndex++)
        {
            var definition = definitions[definitionIndex];

            if (definition.Adjacency is not { } adjacency)
            {
                if (create)
                {
                    Retire(model, definition.Identity);
                }

                continue;
            }

            if (policy is null)
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.NativeFacetUnsupported,
                    "Adjacency requires an actual provider policy for every native CHECK and component.");
            }

            new Application(model, definition, adjacency, policy, create).Apply();
        }
    }

    internal static void Seal(
        GraphBoundAdjacency adjacency
    )
    {
        var model = adjacency.Definition.Sources[0].EntityType.Model;

        foreach (var owned in GraphIndexOwnership
            .For(model)
            .AdjacencyEntities
            .Where(owned =>
                owned.Definition == adjacency.Definition.Identity))
        {
            owned.Seal();
        }
    }

    private static GraphMappingException Conflict(
        string message
    ) => new(GraphMappingFailureReason.SchemaConflict, message);
}
