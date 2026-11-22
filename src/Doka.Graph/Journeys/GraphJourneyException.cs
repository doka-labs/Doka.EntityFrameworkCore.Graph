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

/// <summary>Reports journey representation inability without converting it into absence or a fake budget.</summary>
[PublicAPI]
public sealed class GraphJourneyException : GraphException
{
    internal GraphJourneyException(
        GraphJourneyFailureReason journeyReason
    ) : base(
        GraphErrorCode.ResultNotRepresentable,
        journeyReason switch
        {
            GraphJourneyFailureReason.ArrivalNotRepresentable => "An exact journey arrival is not representable.",
            GraphJourneyFailureReason.WitnessNotRepresentable => "The journey witness or index is not representable.",
            _ => throw new ArgumentOutOfRangeException(nameof(journeyReason)),
        })
    {
        JourneyReason = journeyReason;
    }

    /// <summary>Gets the precise journey failure; raw duration failures retain their own authority.</summary>
    public GraphJourneyFailureReason JourneyReason { get; }
}
