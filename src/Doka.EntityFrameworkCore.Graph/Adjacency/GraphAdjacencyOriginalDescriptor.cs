namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves the full typed original decoder independently of simple or multigraph identity.</summary>
internal sealed class GraphAdjacencyOriginalDescriptor
{
    internal GraphAdjacencyOriginalDescriptor(
        int slot,
        IReadOnlyList<string> sourcePaths,
        StoreObjectIdentifier principalTable,
        IReadOnlyList<GraphPropertyDescriptor> scopeTuple,
        IReadOnlyList<GraphPropertyDescriptor> logicalTuple,
        IReadOnlyList<GraphPropertyDescriptor> physicalTuple,
        IReadOnlyList<GraphPropertyDescriptor> scopedPrincipalTuple,
        IReadOnlyList<GraphPropertyDescriptor> witnessTuple
    )
    {
        Slot = slot;
        SourcePaths = GraphAdjacencyDescriptor.Freeze(sourcePaths);
        PrincipalTable = principalTable;
        ScopeTuple = GraphAdjacencyDescriptor.Freeze(scopeTuple);
        LogicalTuple = GraphAdjacencyDescriptor.Freeze(logicalTuple);
        PhysicalTuple = GraphAdjacencyDescriptor.Freeze(physicalTuple);
        ScopedPrincipalTuple = GraphAdjacencyDescriptor.Freeze(scopedPrincipalTuple);
        WitnessTuple = GraphAdjacencyDescriptor.Freeze(witnessTuple);
    }

    internal int Slot { get; }
    internal IReadOnlyList<string> SourcePaths { get; }
    internal StoreObjectIdentifier PrincipalTable { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> ScopeTuple { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> LogicalTuple { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> PhysicalTuple { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> ScopedPrincipalTuple { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> WitnessTuple { get; }

    internal GraphAdjacencyOriginalDescriptor Rebind(
        IModel model
    ) => new(
        Slot,
        SourcePaths,
        PrincipalTable,
        ScopeTuple
            .Select(property => property.Rebind(model))
            .ToArray(),
        LogicalTuple
            .Select(property => property.Rebind(model))
            .ToArray(),
        PhysicalTuple
            .Select(property => property.Rebind(model))
            .ToArray(),
        ScopedPrincipalTuple
            .Select(property => property.Rebind(model))
            .ToArray(),
        WitnessTuple
            .Select(property => property.Rebind(model))
            .ToArray());
}
