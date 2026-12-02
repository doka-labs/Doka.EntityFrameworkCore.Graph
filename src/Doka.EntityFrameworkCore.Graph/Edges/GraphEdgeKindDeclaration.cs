namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains a typed native discriminator and its explicit directed and undirected values.</summary>
internal abstract class GraphEdgeKindDeclaration
{
    protected GraphEdgeKindDeclaration(
        GraphPropertySelection selection,
        GraphConstantDeclaration directed,
        GraphConstantDeclaration undirected
    )
    {
        Selection = selection;
        Directed = directed;
        Undirected = undirected;
    }

    internal GraphPropertySelection Selection { get; }
    internal GraphConstantDeclaration Directed { get; }
    internal GraphConstantDeclaration Undirected { get; }

    internal bool EquivalentTo(
        GraphEdgeKindDeclaration other
    ) => Selection.EquivalentTo(other.Selection)
        && Equals(Directed, other.Directed)
        && Equals(Undirected, other.Undirected);
}
