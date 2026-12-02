namespace Doka.Graph;

/// <summary>Retains the raw transition parameters without rebuilding a framework transition.</summary>
internal readonly record struct CalendarZoneTransition(
    long TimeOfDayTicks,
    int Month,
    int Week,
    int Day,
    DayOfWeek DayOfWeek,
    bool IsFixedDateRule
);
