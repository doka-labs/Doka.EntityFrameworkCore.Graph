namespace Doka.Graph;

/// <summary>Preserves exact raw rule boundaries, including their UTC or unspecified kind.</summary>
internal readonly record struct CalendarZoneRule(
    DateTime DateStart,
    DateTime DateEnd,
    long DaylightDeltaTicks,
    long BaseUtcOffsetDeltaTicks,
    bool NoDaylightTransitions,
    CalendarZoneTransition DaylightTransitionStart,
    CalendarZoneTransition DaylightTransitionEnd
);
