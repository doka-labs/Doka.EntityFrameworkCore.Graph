namespace Doka.Graph;

/// <summary>Retains one classified exact lower pair without materializing an unprojectable state.</summary>
internal readonly record struct GraphJourneyBoundaryCandidate(
    GraphJourneyPriority Priority,
    bool Duration
);
