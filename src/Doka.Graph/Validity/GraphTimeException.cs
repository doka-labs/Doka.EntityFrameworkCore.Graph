namespace Doka.Graph;

/// <summary>Reports a classified temporal input failure before a graph mutation changes persistent state.</summary>
/// <remarks>
/// Input details are available to the caller for error handling. They are not automatically logged
/// or exported as diagnostic tags. A converter's own exception is preserved instead of wrapped here.
/// </remarks>
[PublicAPI]
public sealed class GraphTimeException : ArgumentException
{
    /// <summary>Creates an error from a rule that has already identified the invalid input.</summary>
    /// <param name="reason">The temporal rule that rejected the input.</param>
    /// <param name="message">The explanation without embedded input values.</param>
    /// <param name="originalValue">The original scalar input, when one scalar identifies the failure.</param>
    /// <param name="effectiveValue">The converted or would-be normalized scalar value.</param>
    /// <param name="originalWindow">The original interval input, when interval validation failed.</param>
    /// <param name="effectiveWindow">The converted or would-be normalized interval at the failure.</param>
    internal GraphTimeException(
        GraphTimeFailureReason reason,
        string message,
        DateTime? originalValue = null,
        DateTime? effectiveValue = null,
        GraphTimeWindow? originalWindow = null,
        GraphTimeWindow? effectiveWindow = null
    )
        : base(message)
    {
        Reason = reason;
        OriginalValue = originalValue;
        EffectiveValue = effectiveValue;
        OriginalWindow = originalWindow;
        EffectiveWindow = effectiveWindow;
    }

    /// <summary>Gets the stable classification of the rejected input.</summary>
    public GraphTimeFailureReason Reason { get; }

    /// <summary>Gets the original scalar input, when a scalar identifies the failure.</summary>
    public DateTime? OriginalValue { get; }

    /// <summary>Gets the converted or would-be normalized scalar; a rejected value was not stored.</summary>
    public DateTime? EffectiveValue { get; }

    /// <summary>Gets the original interval input, when interval validation failed.</summary>
    public GraphTimeWindow? OriginalWindow { get; }

    /// <summary>Gets the converted or would-be normalized interval; a rejected interval was not stored.</summary>
    public GraphTimeWindow? EffectiveWindow { get; }
}
