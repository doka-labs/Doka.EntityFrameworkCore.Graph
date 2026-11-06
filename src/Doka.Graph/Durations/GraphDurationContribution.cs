namespace Doka.Graph;

/// <summary>Preserves a raw true domain and exact original phase before any operational clipping or ceiling.</summary>
internal readonly record struct GraphDurationContribution
{
    internal GraphDurationContribution(
        GraphJourneyTemporalRange domain,
        GraphDurationFunction function,
        BigInteger originShift
    )
    {
        if (function.ElapsedTicks <= 0)
        {
            throw new GraphDurationException(GraphDurationFailureReason.InvalidRate);
        }

        Domain = domain;
        Function = function;
        OriginShift = originShift;
    }

    internal GraphJourneyTemporalRange Domain { get; }

    /// <summary>Gets the shared duration function, interpreted once in prototype coordinates.</summary>
    internal GraphDurationFunction Function { get; }

    /// <summary>Gets phase translation: raw numerator is c+p*(departure-OriginShift), never a fragment reset.</summary>
    internal BigInteger OriginShift { get; }
}
