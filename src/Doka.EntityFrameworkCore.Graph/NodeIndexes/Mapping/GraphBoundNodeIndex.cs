namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Keeps a named definition and its compatible source contributions together.</summary>
internal sealed class GraphBoundNodeIndex
{
    internal GraphBoundNodeIndex(
        GraphNodeIndexDeclaration declaration,
        IReadOnlyList<GraphBoundNodeIndexSource> sources
    )
    {
        Declaration = declaration;
        Sources = sources;
    }

    internal GraphNodeIndexDeclaration Declaration { get; }
    internal IReadOnlyList<GraphBoundNodeIndexSource> Sources { get; }
    internal GraphNodeIndexTables? Tables { get; set; }
    internal GraphNodeIndexRevisionOwnerDescriptor? RevisionOwner { get; set; }
}
