namespace Doka.Graph;

/// <summary>Counts backing slots of active owners, separately from semantic retained-record units.</summary>
/// <remarks>Owner withdrawal ends this gauge; it does not assert that the GC has reclaimed an array.</remarks>
internal enum GraphObservationStorage
{
    ArenaSlots,
    StateKeyEntries,
    ProjectionSlots,
    DominanceBuckets,
    DominanceEntries,
    OrderedAgenda,
    FairAgenda,
    DurationRows,
    DurationStreams,
    CalendarPending,
    CutRows,
    ZoneCuts,
    ZoneCells,
    AvailabilityRows,
    TargetTailRows,
    SelectedIntervals,
    WeightedFrontier,
    WeightedFrontierIndex,
    SignedWorklist,
    SignedWorklistIndex,
    StructuralPrefetchSources,
    StructuralPrefetchRows,
    StructuralPairMap,
    StructuralPairFrontier,
    StructuralPairWitness,
    Count,
}
