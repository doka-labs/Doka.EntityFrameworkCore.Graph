namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Connects declarations to convention metadata for the bounded schema pass only.</summary>
internal sealed class GraphBoundDefinition
{
    internal GraphBoundDefinition(
        GraphDefinitionDeclaration declaration,
        Type graphKeyType,
        Type nodeKeyType,
        Type edgeKeyType,
        IReadOnlyList<GraphBoundSource> sources,
        GraphPrivateProofDescriptor? privateInstanceProofs
    )
    {
        Declaration = declaration;
        GraphKeyType = graphKeyType;
        NodeKeyType = nodeKeyType;
        EdgeKeyType = edgeKeyType;
        Sources = sources;
        PrivateInstanceProofs = privateInstanceProofs;
    }

    internal GraphDefinitionDeclaration Declaration { get; }
    internal Type AccessType => Declaration.AccessType;
    internal string Identity => Declaration.Identity ?? AccessType.FullName ?? AccessType.Name;

    internal GraphKind Kind => Declaration.Kind
        ?? throw new GraphMappingException("A graph definition must select its structural kind explicitly.");

    internal bool IsMultigraph => Declaration.IsMultigraph;
    internal bool AllowSelfEdges => Declaration.AllowSelfEdges;
    internal Type GraphKeyType { get; }
    internal Type NodeKeyType { get; }
    internal Type EdgeKeyType { get; }
    internal GraphInstanceKey? FixedInstanceKey => Declaration.FixedInstance?.Instance;
    internal IReadOnlyList<GraphBoundSource> Sources { get; }
    internal GraphPrivateProofDescriptor? PrivateInstanceProofs { get; }
    internal GraphBoundAdjacency? Adjacency { get; set; }
    internal IReadOnlyList<GraphBoundHostReadProof> HostReadProofs { get; set; } = [];
    internal IReadOnlyList<GraphBoundNodeIndex> NodeIndexes { get; set; } = [];
}
