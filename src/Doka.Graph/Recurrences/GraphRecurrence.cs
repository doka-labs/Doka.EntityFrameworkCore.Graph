namespace Doka.Graph;

/// <summary>Describes a declared availability recurrence rather than an executable callback or scheduler.</summary>
/// <remarks>Preparation accepts the declared rule forms and validates their data before execution.</remarks>
[PublicAPI]
public abstract record GraphRecurrence
{
    /// <summary>Repeats one positive UTC window at a positive elapsed period.</summary>
    /// <param name="FirstWindow">The first raw window; missing endpoints retain their actual infinities.</param>
    /// <param name="Period">The positive elapsed period, independent of edge traversal duration.</param>
    /// <param name="Bounds">The independently optional valid-occurrence and contribution bounds.</param>
    [PublicAPI]
    public sealed record UtcPeriodic(
        GraphTimeWindow FirstWindow,
        TimeSpan Period,
        GraphRecurrenceBounds Bounds = default
    ) : GraphRecurrence;

    /// <summary>Generates availability from an explicit local calendar pattern and declared time zone.</summary>
    /// <param name="Pattern">The structured, anchor-aligned pattern.</param>
    /// <param name="TimeZoneId">The identifier of the explicitly supplied or resolved framework zone.</param>
    /// <param name="AnchorUtc">The UTC phase anchor; its local date selects the first possible position.</param>
    /// <param name="Window">The explicit local-boundary or elapsed-duration window form.</param>
    /// <param name="ClockResolution">The required gap and fold strategies.</param>
    /// <param name="GeneratedWindowPolicy">The explicit response to empty or reversed selected windows.</param>
    /// <param name="Bounds">The independent logical-count and UTC contribution bounds.</param>
    [PublicAPI]
    public sealed record Calendar(
        GraphCalendarPattern Pattern,
        string TimeZoneId,
        DateTime AnchorUtc,
        GraphCalendarWindow Window,
        GraphClockResolution ClockResolution,
        GraphGeneratedWindowPolicy GeneratedWindowPolicy,
        GraphRecurrenceBounds Bounds = default
    ) : GraphRecurrence;
}
