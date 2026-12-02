namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves one total native adjacency predicate from the existing provider policy.</summary>
internal sealed record GraphAdjacencyCheckRequirement(
    IConventionEntityType EntityType,
    IReadOnlyList<IConventionProperty> Properties,
    string Purpose,
    string Sql
);
