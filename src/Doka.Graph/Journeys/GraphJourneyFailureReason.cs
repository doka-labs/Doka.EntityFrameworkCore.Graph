namespace Doka.Graph;

/// <summary>Distinguishes temporal arrival range from actual witness or index representation range.</summary>
[PublicAPI]
public enum GraphJourneyFailureReason
{
    /// <summary>A relevant exact arrival cannot be represented on the DateTime axis.</summary>
    ArrivalNotRepresentable,

    /// <summary>The actual required witness, hop or index representation cannot be materialized.</summary>
    WitnessNotRepresentable,
}
