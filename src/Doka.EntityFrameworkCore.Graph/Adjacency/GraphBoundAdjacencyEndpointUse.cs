namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Binds a complete FK and its canonical equality columns at one actual dependent table.</summary>
internal sealed record GraphBoundAdjacencyEndpointUse(
    GraphAdjacencyEndpointSide Side,
    IConventionEntityType EntityType,
    IReadOnlyList<IConventionProperty> Witness,
    IReadOnlyList<IConventionProperty> Selected,
    IReadOnlyList<IConventionProperty> Equality,
    IReadOnlyList<GraphAdjacencyColumnEquality> Equalities,
    IReadOnlyList<IConventionProperty> Principal
);
