namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns transient bindings only until native schema conventions have completed.</summary>
internal sealed class GraphBoundSource
{
    internal GraphBoundSource(
        GraphSourceDeclaration declaration,
        IConventionEntityType entityType,
        string path,
        GraphBoundSource? owner
    )
    {
        Declaration = declaration;
        EntityType = entityType;
        Path = path;
        Owner = owner;
    }

    internal GraphSourceDeclaration Declaration { get; }
    internal IConventionEntityType EntityType { get; }
    internal GraphSourceKind Kind => Declaration.Kind;
    internal bool GraphOwned => Declaration.GraphOwned;
    internal string Path { get; }
    internal GraphBoundSource? Owner { get; }
    internal GraphBoundKey? GraphKey { get; set; }
    internal GraphBoundKey? Key { get; set; }
    internal GraphBoundKey? SourceKey { get; set; }
    internal GraphBoundKey? TargetKey { get; set; }
    internal IConventionProperty? EdgeKind { get; set; }
    internal GraphPrivateProofDescriptor? PrivateProofs { get; set; }
    internal List<GraphBoundOrder> Order { get; } = [];
    internal List<GraphBoundRole> Roles { get; } = [];
}
