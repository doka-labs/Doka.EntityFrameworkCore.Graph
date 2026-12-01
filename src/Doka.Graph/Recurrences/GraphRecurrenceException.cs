namespace Doka.Graph;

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
