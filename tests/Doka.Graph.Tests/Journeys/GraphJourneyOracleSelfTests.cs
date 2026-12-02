namespace Doka.Graph.Tests;

/// <summary>Pins the test reference against literal answers before production comparisons use it.</summary>
public sealed partial class GraphJourneyOracleSelfTests
{
    private static JourneyOracleEdge Edge(
        int key,
        string from,
        string to,
        long start,
        long end,
        long duration
    )
    {
        var domain = new JourneyOracleWindow(start, end);

        return new JourneyOracleEdge(key, from, to, [domain], [new JourneyOracleSection(domain, duration, 0, 1)]);
    }

    private static GraphJourneyRequest Request(
        GraphJourneyObjective objective,
        GraphJourneyStartMode start = GraphJourneyStartMode.Exact
    ) => new(Utc(0), start, GraphJourneyWaitMode.Forbidden, objective);

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);
}
