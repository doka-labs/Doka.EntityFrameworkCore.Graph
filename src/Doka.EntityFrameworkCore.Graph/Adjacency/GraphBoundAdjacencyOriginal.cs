namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Groups only aliases proved to share one complete native original address and role meaning.</summary>
internal sealed class GraphBoundAdjacencyOriginal
{
    internal GraphBoundAdjacencyOriginal(
        int slot,
        IReadOnlyList<GraphBoundSource> sources,
        StoreObjectIdentifier principalTable,
        IReadOnlyList<IConventionProperty> scope,
        IReadOnlyList<IConventionProperty> logical,
        IReadOnlyList<IConventionProperty> physical,
        IReadOnlyList<IConventionProperty> principal
    )
    {
        Slot = slot;
        Sources = GraphAdjacencyDescriptor.Freeze(sources);
        PrincipalTable = principalTable;
        Scope = GraphAdjacencyDescriptor.Freeze(scope);
        Logical = GraphAdjacencyDescriptor.Freeze(logical);
        Physical = GraphAdjacencyDescriptor.Freeze(physical);
        Principal = GraphAdjacencyDescriptor.Freeze(principal);
    }

    internal int Slot { get; }
    internal IReadOnlyList<GraphBoundSource> Sources { get; }
    internal IConventionEntityType PrincipalEntity => Sources[0].EntityType;
    internal StoreObjectIdentifier PrincipalTable { get; }
    internal IReadOnlyList<IConventionProperty> Scope { get; }
    internal IReadOnlyList<IConventionProperty> Logical { get; }
    internal IReadOnlyList<GraphBoundKeyComponent> LogicalComponents => Sources[0].Key?.Components ?? [];
    internal IReadOnlyList<IConventionProperty> Physical { get; }
    internal IReadOnlyList<IConventionProperty> Principal { get; }
    internal IReadOnlyList<IConventionProperty> Witness { get; set; } = [];
    internal IReadOnlyList<IConventionProperty> Selected { get; set; } = [];
    internal List<GraphAdjacencyColumnEquality> Equalities { get; } = [];
}
