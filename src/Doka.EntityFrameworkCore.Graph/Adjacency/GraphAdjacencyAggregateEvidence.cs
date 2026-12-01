namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains raw set-based owner, orientation and compact-map evidence without provider
/// interpretation.</summary>
internal readonly record struct GraphAdjacencyAggregateEvidence(
    long Orientations,
    long FirstOrientation,
    long SecondOrientation,
    long WrongOrientations,
    long Owners,
    long WrongOwners,
    long OriginalMaps,
    long PositiveOriginalMaps
);
