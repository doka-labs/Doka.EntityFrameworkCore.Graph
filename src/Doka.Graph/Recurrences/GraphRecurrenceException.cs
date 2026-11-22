namespace Doka.Graph;

/// <summary>Classifies invalid recurrence rule data independently of diagnostic message wording.</summary>
[PublicAPI]
public enum GraphRecurrenceFailureReason
{
    /// <summary>A fixed UTC period is zero or negative.</summary>
    InvalidPeriod,

    /// <summary>A supplied valid-occurrence count is zero or negative.</summary>
    InvalidOccurrenceCount,

    /// <summary>The supplied recurrence is not a declared supported rule form.</summary>
    UnsupportedRule,

    /// <summary>A calendar pattern has invalid day, month or interval parameters.</summary>
    InvalidCalendarPattern,

    /// <summary>A required clock or generated-window policy is absent or unknown.</summary>
    InvalidClockPolicy,

    /// <summary>A local window has missing or invalid clock, day-offset or elapsed-duration data.</summary>
    InvalidCalendarWindow,

    /// <summary>The requested target day does not exist and its explicit policy rejects it.</summary>
    MissingCalendarDay,

    /// <summary>A required local clock value has no real UTC inverse.</summary>
    NonexistentLocalTime,

    /// <summary>A required local clock value has two UTC inverses and its policy rejects them.</summary>
    AmbiguousLocalTime,

    /// <summary>A needed calendar value or literal replacement is outside the UTC clock-map range.</summary>
    ClockRange,

    /// <summary>The framework zone snapshot has an unsupported or malformed closed schema.</summary>
    UnsupportedZoneSchema,

    /// <summary>A needed clock map cannot satisfy the qualified one/two-inverse contract.</summary>
    UnsupportedClockMap,

    /// <summary>A selected generated window has equal UTC boundaries.</summary>
    EmptyGeneratedWindow,

    /// <summary>A selected generated window ends before it starts.</summary>
    ReversedGeneratedWindow,
}

/// <summary>Reports invalid recurrence input without swallowing time-policy or native source failures.</summary>
[PublicAPI]
public sealed class GraphRecurrenceException : ArgumentException
{
    /// <summary>Creates a rule-data failure with its actual parameter and machine-readable reason.</summary>
    internal GraphRecurrenceException(
        GraphRecurrenceFailureReason reason,
        string message,
        string parameterName
    ) : base(message, parameterName)
    {
        Reason = reason;
    }

    /// <summary>Gets the recurrence-specific validation reason.</summary>
    public GraphRecurrenceFailureReason Reason { get; }
}
