namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Augments an original-edge relation with a qualified maintained-adjacency predicate.</summary>
internal abstract class GraphRelationalSetAdjacency
{
    internal abstract Expression IncidentOriginal(
        GraphSourceDescriptor source,
        Expression edge,
        IReadOnlyList<Expression> anchor,
        GraphTraversalDirection direction
    );
}
