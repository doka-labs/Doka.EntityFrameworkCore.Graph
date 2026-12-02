namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains a real node principal and its selected complete native witness.</summary>
internal sealed class GraphBoundAdjacencyEndpoint
{
    internal GraphBoundAdjacencyEndpoint(
        int slot,
        GraphBoundSource source,
        IReadOnlyList<IConventionProperty> scope,
        IReadOnlyList<IConventionProperty> principal
    )
    {
        Slot = slot;
        Source = source;
        Scope = GraphAdjacencyDescriptor.Freeze(scope);
        Principal = GraphAdjacencyDescriptor.Freeze(principal);
    }

    internal int Slot { get; }
    internal GraphBoundSource Source { get; }
    internal IConventionEntityType PrincipalEntity => Source.EntityType;
    internal IReadOnlyList<IConventionProperty> Scope { get; }
    internal IReadOnlyList<IConventionProperty> Principal { get; }
    internal GraphConstantValue? SelectedKind { get; init; }
    internal List<GraphBoundAdjacencyEndpointUse> Uses { get; } = [];
}
