namespace Doka.Graph;

/// <summary>Counts completed mechanical work at its actual owner; values are counts, never elapsed time.</summary>
internal enum GraphObservationMetric
{
    // Shared arena, map and projection owners consume this first group.
    LabelCommits,
    LabelRetirements,

    /// <summary>References acquired, including each committed payload's initial caller reference.</summary>
    AliasAcquisitions,
    AliasReleases,
    Compensations,
    MapInserts,
    MapReplacements,
    MapRemovals,
    MapClearedEntries,
    ProjectionRowsCommitted,

    /// <summary>Complete projection values stored into owned slots, including initial materialization.</summary>
    ProjectionRowsCopied,
    ProjectionRowsCleared,
    ProjectionSlotsCleared,
    ArenaPayloadClears,

    /// <summary>List growth copies inferred from its prior Count; a runtime model, not a heap measurement.</summary>
    ModeledArenaGrowthCopies,

    // Observation-only synchronous scans count visited slots, parent links and map entries.
    ObservationArenaSlotsScanned,
    ObservationParentLinksScanned,
    ObservationMapEntriesScanned,

    // Duration/recurrence owners count their actual rows, comparisons, selected positions and partners.
    DurationRowsValidated,
    DurationAgreementChecks,
    DurationRowsCopied,
    DurationPrefixDrops,
    PreparedSectionsScanned,
    UtcPositionsSelected,
    UtcPositionsSkipped,
    CalendarPositionsExamined,
    CalendarOccurrencesAccepted,
    ClockInversions,
    ClockCoefficientProbes,
    ClockCandidatesComposed,
    ClockPartnersComposed,
    CutsCopied,

    /// <summary>Cut rows submitted to a sort; this does not estimate BCL comparison counts.</summary>
    CutsSorted,
    CutsMerged,

    /// <summary>Zone boundaries submitted to a sort; this does not estimate BCL comparison counts.</summary>
    ZoneCutsSorted,
    ZoneDuplicateCutsRemoved,
    ZoneCellsCreated,
    AvailabilityWindowsScanned,
    AvailabilityRowsCopied,
    AvailabilityPrefixDrops,

    // Journey's actual source calls count calls/EOFs and handed-off rows separately.
    EdgeSourceOpens,
    EdgeSourceReads,
    EdgeSourceEofs,
    EdgeRowsReturned,
    AvailabilitySourceOpens,
    AvailabilitySourceReads,
    AvailabilitySourceEofs,
    AvailabilityRowsReturned,
    DurationSourceOpens,
    DurationSourceReads,
    DurationSourceEofs,
    DurationRowsReturned,
    IntervalInversions,
    DominanceComparisons,
    OutputStepsConstructed,
    OutputStepsCleared,
    ReconstructionLinksScanned,
    CursorCleanups,
    BatchCleanups,
    WorkCleanups,
    WeightedFrontierInsertions,
    WeightedFrontierReplacements,

    /// <summary>Concrete edge examinations admitted by the root execution's optional budgets.</summary>
    ExaminedTransitions,

    /// <summary>Bounds fixed storage and is not a work metric.</summary>
    Count,
}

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

/// <summary>Names actual wide values; magnitude is signed encoded bytes, not unique CLR backing bytes.</summary>
internal enum GraphObservationNumeric
{
    PriorityPrimary,
    TemporalBound,
    DurationOrigin,
    DurationCoefficient,
    InverseIntermediate,
    BoundaryPrimary,
    Count,
}

/// <summary>Marks incomplete or inconsistent measurement without changing the observed query's outcome.</summary>
[Flags]
internal enum GraphObservationInvalidity
{
    None = 0,
    ArithmeticOverflow = 1,
    RoleUnderflow = 2,
    InvalidIdentifier = 4,
    InvalidAmount = 8,
    CapacityUnderflow = 16,
    CounterMismatch = 32,
    IdentityMismatch = 64,
    CollectorReused = 128,
    InvalidArena = 256,
}
