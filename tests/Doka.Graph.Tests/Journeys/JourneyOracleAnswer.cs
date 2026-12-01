namespace Doka.Graph.Tests;

/// <summary>Owns one mathematical answer; arbitrary-witness callers compare existence, not its chosen branch.</summary>
internal sealed class JourneyOracleAnswer
{
    internal JourneyOracleAnswer(
        GraphJourneyObjective objective,
        BigInteger arrivalTicks,
        long? firstDepartureTicks,
        BigInteger totalWaitingTicks,
        JourneyOracleStep[] steps
    )
    {
        Objective = objective;
        ArrivalTicks = arrivalTicks;
        FirstDepartureTicks = firstDepartureTicks;
        TotalWaitingTicks = totalWaitingTicks;
        Steps = Array.AsReadOnly(steps);
    }

    internal GraphJourneyObjective Objective { get; }

    internal BigInteger ArrivalTicks { get; }

    internal long? FirstDepartureTicks { get; }

    internal BigInteger TotalWaitingTicks { get; }

    internal IReadOnlyList<JourneyOracleStep> Steps { get; }

    internal int HopCount => Steps.Count;

    internal BigInteger DurationTicks => FirstDepartureTicks is { } first
        ? ArrivalTicks - first
        : BigInteger.Zero;

    internal BigInteger PrimaryValue => Objective is GraphJourneyObjective.Fastest
        ? DurationTicks
        : ArrivalTicks;
}
