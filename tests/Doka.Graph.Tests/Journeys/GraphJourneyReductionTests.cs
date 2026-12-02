namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyReductionTests
{
    private static GraphJourneyWitness<string, int> Witness(
        long arrival,
        long first,
        long waiting,
        long hops,
        long? localMaximum = null
    ) => new(
        GraphJourneyReadSourceFixture<string>.Node(
            "V",
            maximumStay: localMaximum is { } maximum
                ? TimeSpan.FromTicks(maximum)
                : null),
        arrival,
        first,
        waiting,
        hops,
        11,
        EdgeKind.Directed,
        false,
        first,
        false,
        default);

    private static JourneyOracleEdge Constant(
        int key,
        string from,
        string to,
        long duration,
        long first,
        long end
    ) => new(
        key,
        from,
        to,
        [new JourneyOracleWindow(first, end)],
        [new JourneyOracleSection(new JourneyOracleWindow(first, end), duration, 0, 1)]);

    private static GraphJourneyNodeFacts<string> Node(
        string key
    ) => GraphJourneyReadSourceFixture<string>.Node(key);

    private static GraphJourneyRequest Exact(
        GraphJourneyObjective objective
    ) => new(Utc(0), GraphJourneyStartMode.Exact, GraphJourneyWaitMode.Allowed, objective);

    private static GraphQueryOptions Measured() => new() { MaxRetainedSearchStates = 100_000 };

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);
}
