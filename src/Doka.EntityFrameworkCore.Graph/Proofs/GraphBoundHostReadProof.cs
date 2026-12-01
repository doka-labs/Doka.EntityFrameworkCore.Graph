namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Holds actual convention metadata only during the existing compiler pass.</summary>
internal sealed class GraphBoundHostReadProof
{
    public GraphBoundHostReadProof(
        GraphHostReadProofDeclaration declaration,
        GraphBoundSource? owner,
        IReadOnlyList<GraphBoundSource> sources,
        IReadOnlyList<GraphBoundHostReadDependency> dependencies
    )
    {
        Declaration = declaration;
        Owner = owner;
        Sources = sources;
        Dependencies = dependencies;
    }

    internal GraphHostReadProofDeclaration Declaration { get; }
    internal GraphBoundSource? Owner { get; }
    internal IReadOnlyList<GraphBoundSource> Sources { get; }
    internal IReadOnlyList<GraphBoundHostReadDependency> Dependencies { get; }
}
