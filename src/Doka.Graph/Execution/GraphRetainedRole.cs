namespace Doka.Graph;

/// <summary>Names the closed mechanical owners in the qualified core observation program.</summary>
/// <remarks>Aliases have their own holder roles; they never acquire a second LabelPayload unit.</remarks>
internal enum GraphRetainedRole : byte
{
    Unclassified,
    LabelPayload,
    StateKeyEntry,
    DominanceBucket,
    DominanceEntry,
    StateWork,
    DiscoveryWork,
    DepartureWork,
    IntervalWork,
    AgendaTicket,
    SourceCursor,
    TemporalContinuation,
    ProjectionBatch,
    ProjectionRow,
    AvailabilityWorkingRow,
    DurationWorkingRow,
    CalendarOccurrence,
    ClockCandidate,
    CutRow,
    Scratch,
    ZoneCut,
    ZoneCell,
    TailProofOwner,
    TailWindowRow,
    SelectedInterval,
    BoundarySummary,
    IncumbentAlias,
    TimedOutputStep,

    /// <summary>Bounds fixed storage and is not a record role.</summary>
    Count,
}
