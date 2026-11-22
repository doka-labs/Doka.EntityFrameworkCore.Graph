namespace Doka.Graph;

/// <summary>Describes a structured calendar phase without a textual recurrence grammar.</summary>
[PublicAPI]
public abstract record GraphCalendarPattern
{
    /// <summary>Matches the anchor's local date and every positive number of local days afterward.</summary>
    /// <param name="IntervalDays">The positive local-day step.</param>
    [PublicAPI]
    public sealed record Daily(int IntervalDays) : GraphCalendarPattern;

    /// <summary>Matches one weekday on or after the anchor, then the declared number of weeks.</summary>
    /// <param name="IntervalWeeks">The positive seven-day step multiplier.</param>
    /// <param name="Day">The selected weekday, independent of culture or an ISO week number.</param>
    [PublicAPI]
    public sealed record Weekly(
        int IntervalWeeks,
        DayOfWeek Day
    ) : GraphCalendarPattern;

    /// <summary>Matches an original requested day in anchor-aligned target months.</summary>
    /// <param name="IntervalMonths">The positive month step.</param>
    /// <param name="Day">The original requested day from one through thirty-one.</param>
    /// <param name="MissingDay">The explicit strategy for a day absent from a target month.</param>
    [PublicAPI]
    public sealed record Monthly(
        int IntervalMonths,
        int Day,
        GraphMissingDay MissingDay
    ) : GraphCalendarPattern;

    /// <summary>Matches an original month and day in anchor-aligned target years.</summary>
    /// <param name="IntervalYears">The positive year step.</param>
    /// <param name="Month">The requested month from one through twelve.</param>
    /// <param name="Day">The original requested day from one through thirty-one.</param>
    /// <param name="MissingDay">The explicit strategy for a date absent from a target year.</param>
    [PublicAPI]
    public sealed record Yearly(
        int IntervalYears,
        int Month,
        int Day,
        GraphMissingDay MissingDay
    ) : GraphCalendarPattern;
}
