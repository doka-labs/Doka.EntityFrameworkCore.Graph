namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyAcceptanceTests
{
    /// <summary>The finite endpoints are literal fixture data, not a limit inserted by the search.</summary>
    private static JourneyOracleEdge Edge(
        int key,
        string from,
        string to,
        long duration,
        long start = 0,
        long end = 101
    ) => new(
        key,
        from,
        to,
        [new JourneyOracleWindow(start, end)],
        [new JourneyOracleSection(new JourneyOracleWindow(start, end), duration, 0, 1)]);

    private static JourneyOracleEdge Affine(
        int key,
        string from,
        string to,
        long start,
        long end,
        BigInteger intercept,
        BigInteger slope,
        long denominator
    ) => new(
        key,
        from,
        to,
        [new JourneyOracleWindow(start, end)],
        [new JourneyOracleSection(new JourneyOracleWindow(start, end), intercept, slope, denominator)]);

    private static JourneyOracleGraph WaitingSeries() => CreateGraph(
        ["A", "B", "C", "D"],
        Edge(11, "A", "B", 10),
        Edge(12, "B", "C", 10, start: 20),
        Edge(13, "C", "D", 10, start: 40));

    private static JourneyOracleGraph WaitOnce() => CreateGraph(
        ["A", "B", "C"],
        Edge(11, "A", "B", 10),
        Edge(12, "B", "C", 1, start: 20, end: 30));

    private static JourneyOracleGraph TimeObjectives() => CreateGraph(
        ["A", "B", "D"],
        Edge(11, "A", "B", 10, end: 51),
        Edge(12, "B", "D", 10, end: 51),
        Edge(13, "A", "D", 5, start: 30, end: 51));

    private static JourneyOracleGraph HopTies(
        bool betterPrimary
    ) => betterPrimary
        ? CreateGraph(
            ["A", "B", "C", "E", "D"],
            Edge(11, "A", "D", 20),
            Edge(12, "A", "B", 10),
            Edge(13, "B", "D", 10),
            Edge(14, "A", "C", 6),
            Edge(15, "C", "E", 6),
            Edge(16, "E", "D", 7))
        : CreateGraph(["A", "B", "D"], Edge(11, "A", "D", 20), Edge(12, "A", "B", 10), Edge(13, "B", "D", 10));

    private static JourneyOracleGraph LaterVisit() => CreateGraph(
        ["A", "C", "B", "D"],
        Edge(11, "A", "B", 0),
        Edge(12, "A", "C", 9),
        Edge(13, "C", "B", 0),
        Edge(14, "B", "D", 1, start: 10, end: 11));

    private static JourneyOracleGraph SourceReturn() => CreateGraph(
        ["A", "B", "D"],
        Edge(11, "A", "B", 10, end: 1),
        Edge(12, "B", "A", 0, start: 10, end: 11),
        Edge(13, "A", "D", 5, start: 20, end: 21));

    private static JourneyOracleGraph Repeating(
        bool zero
    ) => CreateGraph(
        ["A", "B", "D"],
        Edge(
            11,
            "A",
            "B",
            zero
                ? 0
                : 1,
            end: 5),
        Edge(
            12,
            "B",
            "A",
            zero
                ? 0
                : 1,
            end: 5),
        Edge(
            13,
            "A",
            "D",
            1,
            start: zero
                ? 0
                : 4,
            end: zero
                ? 1
                : 5));

    private static JourneyOracleGraph FastestTie() => CreateGraph(
        ["A", "B", "C", "D"],
        Edge(11, "A", "D", 2, start: 10, end: 21),
        Edge(12, "A", "B", 1, end: 21),
        Edge(13, "B", "C", 0, end: 21),
        Edge(14, "C", "D", 1, end: 21));

    private static JourneyOracleGraph FinalTie() => CreateGraph(
        ["A", "B", "C", "D"],
        Edge(11, "A", "B", 1),
        Edge(12, "B", "D", 1),
        Edge(13, "A", "C", 1),
        Edge(14, "C", "D", 1));

    private static JourneyOracleGraph VisitWait(
        bool spent
    ) => CreateGraph(
        ["A", "B", "D"],
        Edge(11, "A", "B", 1, end: 1),
        Edge(
            12,
            "B",
            "A",
            1,
            start: spent
                ? 2
                : 1,
            end: spent
                ? 3
                : 2),
        Edge(
            13,
            "A",
            "D",
            1,
            start: spent
                ? 5
                : 4,
            end: spent
                ? 6
                : 5));

    private static JourneyOracleGraph NonFifo(
        bool intermediate
    )
    {
        var profile = new JourneyOracleEdge(
            intermediate
                ? 14
                : 11,
            intermediate
                ? "B"
                : "A",
            intermediate
                ? "D"
                : "B",
            [new JourneyOracleWindow(0, 30)],
            [
                new JourneyOracleSection(new JourneyOracleWindow(0, 10), 20, 0, 1),
                new JourneyOracleSection(new JourneyOracleWindow(10, 30), 1, 0, 1),
            ]);

        return intermediate
            ? CreateGraph(
                ["A", "C", "B", "D"],
                Edge(11, "A", "B", 0),
                Edge(12, "A", "C", 10),
                Edge(13, "C", "B", 0),
                profile)
            : CreateGraph(["A", "B"], profile);
    }

    private static GraphJourneyRequest CreateRequest(
        long start = 0,
        GraphJourneyObjective objective = GraphJourneyObjective.EarliestArrival,
        GraphJourneyStartMode mode = GraphJourneyStartMode.Exact,
        GraphJourneyWaitMode wait = GraphJourneyWaitMode.Allowed,
        long? perVisit = null,
        long? total = null,
        long? latestFirst = null,
        long? arrival = null,
        GraphEdgeAvailabilityRule rule = GraphEdgeAvailabilityRule.AtDeparture
    ) => new(
        Utc(start),
        mode,
        wait,
        objective,
        maximumWaitPerVisit: perVisit is { } maximum
            ? TimeSpan.FromTicks(maximum)
            : null,
        maximumTotalWait: total is { } budget
            ? TimeSpan.FromTicks(budget)
            : null,
        latestFirstDeparture: latestFirst is { } departure
            ? Utc(departure)
            : null,
        latestArrival: arrival is { } deadline
            ? Utc(deadline)
            : null,
        edgeAvailabilityRule: rule);

    private static GraphJourneyTraversal<string, string, int> Engine(
        IGraphJourneyReadSource<string, string, int> source,
        GraphJourneyReduction reductions = GraphJourneyReduction.All
    ) => new(source, defaults: s_observed, reductions: reductions);

    private static GraphJourneyNodeFacts<string> Node(
        string key,
        IGraphJourneyAvailabilitySource? availability = null
    ) => GraphJourneyReadSourceFixture<string>.Node(key, availability);

    private static GraphJourneyEdgeFacts<string, int> Facts(
        int key,
        string to,
        long duration
    ) => new(
        new GraphArc<string, int>(
            to,
            key,
            EdgeKind.Directed,
            false,
            true,
            true,
            false),
        Node(to),
        TimeSpan.FromTicks(duration));

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    private static void AssertReleased(
        GraphJourneyReadSourceFixture<string> source
    )
    {
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.False(source.ReaderOpen);
        Assert.NotNull(source.LastExecution);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
    }

    private sealed record CaseData(
        JourneyOracleGraph Graph,
        string Target,
        GraphJourneyRequest Request,
        bool Exists,
        long? Arrival = null,
        long? Duration = null,
        int? Hops = null,
        long? First = null,
        long? Waiting = null,
        string Start = "A"
    );

    // WHY: Domain feeds the GraphDurationSection base; the sample points make this foreign section
    // realistic, and the test checks that Graph rejects it.
    private sealed record SamplePoints(

        // WHY: Domain feeds the GraphDurationSection base; the test checks that Graph rejects this foreign section.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        GraphTimeWindow Domain,

        // WHY: The sample points make this foreign section realistic; the test never reads them on their own.
        // ReSharper disable once NotAccessedPositionalProperty.Local
        IReadOnlyList<(long Position, long Duration)> Points
    ) : GraphDurationSection(Domain);
}
