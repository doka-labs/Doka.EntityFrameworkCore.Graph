namespace Doka.Graph;

/// <summary>Requires an explicit policy for both missing and repeated local clock values.</summary>
/// <param name="Gap">The response to a local value with no real UTC inverse.</param>
/// <param name="Fold">The response to a local value with two real UTC inverses.</param>
[PublicAPI]
public sealed record GraphClockResolution(
    GraphClockGap Gap,
    GraphClockFold Fold
)
{
    /// <summary>Checks the shared explicit-policy contract at preparation and direct resolution boundaries.</summary>
    internal void Validate()
    {
        if (Gap is not (GraphClockGap.SkipOccurrence
                or GraphClockGap.ShiftForward
                or GraphClockGap.FirstValidAfter
                or GraphClockGap.Error)
            || Fold is not (GraphClockFold.Earlier
                or GraphClockFold.Later
                or GraphClockFold.Both
                or GraphClockFold.Error))
        {
            throw new GraphRecurrenceException(
                GraphRecurrenceFailureReason.InvalidClockPolicy,
                "Both gap and fold policies must be explicitly selected.",
                "resolution");
        }
    }
}
