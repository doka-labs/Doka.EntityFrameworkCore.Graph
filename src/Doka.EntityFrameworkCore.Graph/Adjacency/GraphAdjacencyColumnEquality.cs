namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves an already bound native equality without reparsing a source expression.</summary>
internal sealed record GraphAdjacencyColumnEquality(
    IConventionProperty Left,
    IConventionProperty Right
);
