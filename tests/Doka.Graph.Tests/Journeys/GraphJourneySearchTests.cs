namespace Doka.Graph.Tests;

public sealed partial class GraphJourneySearchTests
{
    private static JourneyOracleGraph Corpus(
        int seed
    )
    {
        JourneyOracleWindow[] lifetime = [new(0, 7)];
        JourneyOracleNode[] nodes =
        [
            new("S", lifetime),
            new(
                "V",
                lifetime,
                MinimumTransferTicks: seed % 3 == 2
                    ? 1
                    : null),
            new(
                "W",
                lifetime,
                MaximumStayTicks: seed % 3 == 1
                    ? 1
                    : null),
            new("T", lifetime),
        ];

        JourneyOracleEdge[] edges =
        [
            Constant(11, "S", "V", seed % 3, 0, 6),
            Constant(12, "V", "W", seed % 2, 0, 6),
            Constant(13, "W", "V", 0, 0, 6),
            new(
                14,
                "V",
                "T",
                [new JourneyOracleWindow(0, 6)],
                [
                    new JourneyOracleSection(
                        new JourneyOracleWindow(0, 6),
                        seed % 2 == 0
                            ? 6
                            : 2,
                        seed % 2 == 0
                            ? -1
                            : 1,
                        2),
                ]),
            Constant(15, "W", "T", 1, 2, 6),
            Constant(16, "S", "T", 4, 1, 3),
        ];

        return new JourneyOracleGraph(nodes, edges);
    }

    private static JourneyOracleGraph Graph(
        JourneyOracleEdge[] edges
    ) => new([new JourneyOracleNode("S"), new JourneyOracleNode("V"), new JourneyOracleNode("T")], edges);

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

    private static GraphJourneyRequest Request(
        GraphJourneyObjective objective,
        bool exact = false
    ) => new(
        Utc(0),
        exact
            ? GraphJourneyStartMode.Exact
            : GraphJourneyStartMode.AtOrAfter,
        GraphJourneyWaitMode.Allowed,
        objective);

    private static GraphQueryOptions Measured() => new() { MaxRetainedSearchStates = 100_000 };

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);
}
