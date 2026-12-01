namespace Doka.Graph;

/// <summary>Describes a sampled subset of the real label owners, without acquiring another payload.</summary>
/// <remarks>Noncurrent payloads exclude initial labels and are part of LivePayloads, not additive ownership.</remarks>
internal readonly record struct GraphJourneyOwnershipSubset(
    GraphJourneyOwnershipBoundary Boundary,
    int LivePayloads,
    int CurrentPayloads,
    int InitialPayloads,
    int NoncurrentPayloads,
    int PendingPayloads,
    int FreeSlots,
    int UsedSlots,
    long LiveReferences,
    int MaximumParentDepth
);
