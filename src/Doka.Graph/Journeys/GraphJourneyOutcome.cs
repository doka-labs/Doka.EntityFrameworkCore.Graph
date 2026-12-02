namespace Doka.Graph;

/// <summary>Distinguishes a completed positive journey proof from completed proof of no admissible journey.</summary>
[PublicAPI]
public enum GraphJourneyOutcome
{
    /// <summary>The requested positive proof completed.</summary>
    Found,

    /// <summary>Complete relevant exhaustion proved absence.</summary>
    NoRoute,
}
