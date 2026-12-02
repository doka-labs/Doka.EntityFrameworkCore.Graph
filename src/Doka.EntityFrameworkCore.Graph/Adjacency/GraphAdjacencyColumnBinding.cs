namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains the actual copied native column until final immutable capture.</summary>
internal sealed record GraphAdjacencyColumnBinding(
    IConventionProperty Destination,
    IConventionProperty Source
);
