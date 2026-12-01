namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves a selected native endpoint principal without inventing Host discriminator columns.</summary>
internal sealed class GraphAdjacencyEndpointWitnessDescriptor
{
    internal GraphAdjacencyEndpointWitnessDescriptor(
        int slot,
        string nodeSourcePath,
        string principalEntityName,
        StoreObjectIdentifier principalTable,
        GraphKeyDescriptor canonicalKey,
        IReadOnlyList<GraphPropertyDescriptor> principalTuple,
        IReadOnlyList<GraphPropertyDescriptor> witnessTuple,
        IReadOnlyList<GraphPropertyDescriptor> canonicalEqualityTuple,
        GraphConstantValue? selectedKind,
        GraphAdjacencyEndpointSide side = GraphAdjacencyEndpointSide.From
    )
    {
        Slot = slot;
        NodeSourcePath = nodeSourcePath;
        PrincipalEntityName = principalEntityName;
        PrincipalTable = principalTable;
        CanonicalKey = canonicalKey;
        PrincipalTuple = GraphAdjacencyDescriptor.Freeze(principalTuple);
        WitnessTuple = GraphAdjacencyDescriptor.Freeze(witnessTuple);
        CanonicalEqualityTuple = GraphAdjacencyDescriptor.Freeze(canonicalEqualityTuple);
        SelectedKind = selectedKind;
        Side = side;
    }

    internal int Slot { get; }
    internal string NodeSourcePath { get; }
    internal string PrincipalEntityName { get; }
    internal StoreObjectIdentifier PrincipalTable { get; }
    internal GraphKeyDescriptor CanonicalKey { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> PrincipalTuple { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> WitnessTuple { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> CanonicalEqualityTuple { get; }
    internal GraphConstantValue? SelectedKind { get; }
    internal GraphAdjacencyEndpointSide Side { get; }

    internal GraphAdjacencyEndpointWitnessDescriptor Rebind(
        IModel model
    ) => new(
        Slot,
        NodeSourcePath,
        PrincipalEntityName,
        PrincipalTable,
        CanonicalKey.Rebind(model),
        PrincipalTuple
            .Select(property => property.Rebind(model))
            .ToArray(),
        WitnessTuple
            .Select(property => property.Rebind(model))
            .ToArray(),
        CanonicalEqualityTuple
            .Select(property => property.Rebind(model))
            .ToArray(),
        SelectedKind,
        Side);
}
