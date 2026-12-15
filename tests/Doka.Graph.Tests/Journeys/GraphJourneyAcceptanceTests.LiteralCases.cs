namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyAcceptanceTests
{
    /// <summary>Runs every finite literal with conservative and combined-reduction execution.</summary>
    public static TheoryData<string, int> LiteralCases
    {
        get
        {
            var cases = new TheoryData<string, int>();

            foreach (var literalId in s_literalIds)
            {
                cases.Add(literalId, (int)GraphJourneyReduction.None);
                cases.Add(literalId, (int)GraphJourneyReduction.All);
            }

            return cases;
        }
    }

    /// <summary>Exercises complete exact and exploratory answers for every promised terminal objective.</summary>
    public static TheoryData<GraphJourneyObjective, bool, bool> TerminalModes
    {
        get
        {
            var cases = new TheoryData<GraphJourneyObjective, bool, bool>();
            GraphJourneyObjective[] objectives =
            [
                GraphJourneyObjective.Existence, GraphJourneyObjective.Any,
                GraphJourneyObjective.EarliestArrival, GraphJourneyObjective.Fastest,
            ];

            foreach (var objective in objectives)
            {
                cases.Add(objective, false, false);
                cases.Add(objective, false, true);
                cases.Add(objective, true, false);
                cases.Add(objective, true, true);
            }

            return cases;
        }
    }

    private static CaseData Literal(
        string id
    ) => AcceptanceLiteral011To059(id)
        ?? AcceptanceLiteral066To092(id)
        ?? AcceptanceLiteral112To124(id)
        ?? ExtendedLiteralObjectives(id)
        ?? ExtendedLiteralLimits(id) ?? throw new ArgumentOutOfRangeException(nameof(id));

    private static CaseData? AcceptanceLiteral011To059(
        string id
    )
    {
        return id switch
        {
            "GA-011P" => new CaseData(
                CreateGraph(["A", "B", "C"], Edge(11, "A", "B", 10), Edge(12, "B", "C", 10, start: 20)),
                "C",
                CreateRequest(perVisit: 10, total: 10, arrival: 100),
                true,
                Arrival: 30,
                First: 0,
                Waiting: 10),
            "GA-011N" => new CaseData(
                WaitingSeries(),
                "D",
                CreateRequest(perVisit: 10, total: 19, arrival: 100),
                false),
            "GA-015P" => new CaseData(
                CreateGraph(["A", "B"], Edge(11, "A", "B", 10, start: 10, end: 40)),
                "B",
                CreateRequest(mode: GraphJourneyStartMode.AtOrAfter),
                true,
                Arrival: 20,
                First: 10,
                Waiting: 0),
            "GA-015N" => new CaseData(
                CreateGraph(["A", "B"], Edge(11, "A", "B", 10, start: 10, end: 40)),
                "B",
                CreateRequest(),
                false),
            "GA-022P" => new CaseData(
                TimeObjectives(),
                "D",
                CreateRequest(mode: GraphJourneyStartMode.AtOrAfter, arrival: 50),
                true,
                Arrival: 20,
                Hops: 2),
            "GA-022N" => new CaseData(
                CreateGraph(["A", "B", "D"], Edge(11, "A", "B", 20, end: 1), Edge(12, "B", "D", 1, end: 10)),
                "D",
                CreateRequest(),
                false),
            "GA-024P" => new CaseData(HopTies(false), "D", CreateRequest(), true, Arrival: 20, Hops: 1),
            "GA-024N" => new CaseData(HopTies(true), "D", CreateRequest(), true, Arrival: 19, Hops: 3),
            "GA-028P" or "GA-059P" => new CaseData(
                LaterVisit(),
                "D",
                CreateRequest(perVisit: 2, arrival: 20),
                true,
                Arrival: 11,
                Hops: 3),
            "GA-030P" => new CaseData(
                CreateGraph(
                    ["A", "B"],
                    Affine(
                        11,
                        "A",
                        "B",
                        Origin,
                        Origin + 200,
                        200 - Origin,
                        1,
                        2)),
                "B",
                CreateRequest(start: Origin + 20),
                true,
                Arrival: Origin + 130,
                Duration: 110),
            "GA-054P" => new CaseData(
                CreateGraph(
                    ["A", "B", "C"],
                    Edge(11, "A", "B", 100, start: Origin, end: Origin + 1001),
                    Affine(
                        12,
                        "B",
                        "C",
                        Origin,
                        Origin + 1001,
                        -Origin,
                        1,
                        1)),
                "C",
                CreateRequest(start: Origin, arrival: Origin + 1000),
                true,
                Arrival: Origin + 200),
            _ => null,
        };
    }

    private static CaseData? AcceptanceLiteral066To092(
        string id
    )
    {
        return id switch
        {
            "GA-066P" => new CaseData(
                CreateGraph(["A", "B"], Edge(11, "A", "B", 0, end: 10)),
                "B",
                CreateRequest(arrival: 0),
                true,
                Arrival: 0,
                Duration: 0,
                Hops: 1,
                First: 0),
            "GA-067P" => new CaseData(
                CreateGraph(
                    ["A", "B", "C"],
                    Affine(
                        11,
                        "A",
                        "B",
                        Origin,
                        Origin + 11,
                        1,
                        0,
                        2),
                    Affine(
                        12,
                        "B",
                        "C",
                        Origin,
                        Origin + 11,
                        1,
                        0,
                        2)),
                "C",
                CreateRequest(start: Origin, arrival: Origin + 10),
                true,
                Arrival: Origin + 2,
                Duration: 2,
                Hops: 2),
            "GA-075P" => new CaseData(
                CreateGraph(
                    ["A", "B"],
                    new JourneyOracleEdge(
                        11,
                        "A",
                        "B",
                        [new JourneyOracleWindow(0, 20)],
                        [
                            new JourneyOracleSection(new JourneyOracleWindow(0, 10), 1, 0, 1),
                            new JourneyOracleSection(new JourneyOracleWindow(10, 20), 2, 0, 1),
                        ])),
                "B",
                CreateRequest(start: 10),
                true,
                Arrival: 12,
                Duration: 2),
            "GA-091P" => new CaseData(
                SourceReturn(),
                "D",
                CreateRequest(
                    objective: GraphJourneyObjective.Fastest,
                    mode: GraphJourneyStartMode.AtOrAfter,
                    arrival: 30),
                true,
                Arrival: 25,
                Duration: 5,
                Hops: 1,
                First: 20),
            "GA-091N" => new CaseData(
                SourceReturn(),
                "D",
                CreateRequest(objective: GraphJourneyObjective.Fastest, arrival: 30),
                true,
                Arrival: 25,
                Duration: 25,
                Hops: 3,
                First: 0,
                Waiting: 10),
            "GA-092P" => new CaseData(WaitOnce(), "C", CreateRequest(arrival: 40), true, Arrival: 21, Waiting: 10),
            "GA-092N" => new CaseData(
                WaitOnce(),
                "C",
                CreateRequest(wait: GraphJourneyWaitMode.Forbidden, arrival: 40),
                false),
            _ => null,
        };
    }

    private static CaseData? AcceptanceLiteral112To124(
        string id
    )
    {
        return id switch
        {
            "GA-112P" => new CaseData(
                CreateGraph(["A", "B"], Edge(11, "A", "B", 5, start: 10, end: 11)),
                "B",
                CreateRequest(mode: GraphJourneyStartMode.AtOrAfter, latestFirst: 10, arrival: 15),
                true,
                Arrival: 15,
                First: 10),
            "GA-112N" => new CaseData(
                CreateGraph(["A", "B"], Edge(11, "A", "B", 5, start: 10, end: 11)),
                "B",
                CreateRequest(start: 11, mode: GraphJourneyStartMode.AtOrAfter, latestFirst: 10),
                false),
            "GA-115P" => new CaseData(
                NonFifo(false),
                "B",
                CreateRequest(mode: GraphJourneyStartMode.AtOrAfter, arrival: 30),
                true,
                Arrival: 11,
                First: 10),
            "GA-119P" => new CaseData(
                CreateGraph(["A"]),
                "A",
                CreateRequest(start: 10, objective: GraphJourneyObjective.Fastest, latestFirst: 0, arrival: 10),
                true,
                Arrival: 10,
                Duration: 0,
                Hops: 0,
                Waiting: 0),
            "GA-119N" => new CaseData(
                CreateGraph(["A"]),
                "A",
                CreateRequest(start: 10, latestFirst: 0, arrival: 9),
                false),
            "GA-121P" => new CaseData(
                CreateGraph(["A", "B"], Edge(11, "A", "B", 10, end: 10)),
                "B",
                CreateRequest(rule: GraphEdgeAvailabilityRule.Throughout),
                true,
                Arrival: 10),
            "GA-121N" => new CaseData(
                CreateGraph(["A", "B"], Edge(11, "A", "B", 10, end: 10)),
                "B",
                CreateRequest(start: 9, rule: GraphEdgeAvailabilityRule.Throughout),
                false),
            "GA-124P" => new CaseData(
                Repeating(false),
                "D",
                CreateRequest(wait: GraphJourneyWaitMode.Forbidden, arrival: 5),
                true,
                Arrival: 5,
                Hops: 5,
                First: 0),
            "GA-124N" => new CaseData(
                Repeating(true),
                "D",
                CreateRequest(wait: GraphJourneyWaitMode.Forbidden, arrival: 1),
                true,
                Arrival: 1,
                Hops: 1),
            _ => null,
        };
    }

    private static CaseData? ExtendedLiteralObjectives(
        string id
    )
    {
        return id switch
        {
            "GX-FASTEST" => new CaseData(
                TimeObjectives(),
                "D",
                CreateRequest(
                    objective: GraphJourneyObjective.Fastest,
                    mode: GraphJourneyStartMode.AtOrAfter,
                    arrival: 50),
                true,
                Duration: 5,
                Hops: 1),
            "GX-STARTONLY" => new CaseData(
                CreateGraph(["A", "B"], Edge(11, "A", "B", 10, end: 10)),
                "B",
                CreateRequest(start: 9, arrival: 30),
                true,
                Arrival: 19,
                First: 9),
            "GX-CONTINUOUS-GAP" => new CaseData(
                CreateGraph(
                    ["A", "B"],
                    new JourneyOracleEdge(
                        11,
                        "A",
                        "B",
                        [new JourneyOracleWindow(0, 10), new JourneyOracleWindow(20, 30)],
                        [new JourneyOracleSection(new JourneyOracleWindow(0, 30), 30, 0, 1)])),
                "B",
                CreateRequest(arrival: 40, rule: GraphEdgeAvailabilityRule.Throughout),
                false),
            "GX-ZERO-AT-END" => new CaseData(
                CreateGraph(["A", "B"], Edge(11, "A", "B", 0, end: 10)),
                "B",
                CreateRequest(start: 10),
                false),
            "GX-TICK-ONCE" => new CaseData(
                CreateGraph(
                    ["A", "B"],
                    Affine(
                        11,
                        "A",
                        "B",
                        Origin,
                        Origin + 20,
                        3 - Origin,
                        1,
                        2)),
                "B",
                CreateRequest(start: Origin),
                true,
                Arrival: Origin + 2,
                Duration: 2),
            "GX-FASTEST-TIE" => new CaseData(
                FastestTie(),
                "D",
                CreateRequest(
                    objective: GraphJourneyObjective.Fastest,
                    mode: GraphJourneyStartMode.AtOrAfter,
                    arrival: 20),
                true,
                Duration: 2,
                Hops: 1),
            "GX-JOURNEY-FINALTIE" => new CaseData(FinalTie(), "D", CreateRequest(), true, Arrival: 2, Hops: 2),
            _ => null,
        };
    }

    private static CaseData? ExtendedLiteralLimits(
        string id
    )
    {
        return id switch
        {
            "GX-WAIT-STOP-FAIL" => new CaseData(
                WaitOnce(),
                "C",
                CreateRequest(perVisit: 9, total: 100, arrival: 30),
                false),
            "GX-WAIT-TOTAL-EQ" => new CaseData(
                WaitingSeries(),
                "D",
                CreateRequest(perVisit: 10, total: 20, arrival: 60),
                true,
                Arrival: 50,
                Waiting: 20),
            "GX-WAIT-VISIT" => new CaseData(
                VisitWait(false),
                "D",
                CreateRequest(perVisit: 2, total: 2, arrival: 5),
                true,
                Arrival: 5,
                Duration: 5,
                Hops: 3,
                Waiting: 2),
            "GX-WAIT-TOTAL-NORESET" => new CaseData(
                VisitWait(true),
                "D",
                CreateRequest(perVisit: 2, total: 2, arrival: 10),
                false),
            "GX-DEPART-DEADLINE-FAIL" => new CaseData(
                CreateGraph(["A", "B"], Edge(11, "A", "B", 1, start: 11)),
                "B",
                CreateRequest(mode: GraphJourneyStartMode.AtOrAfter, latestFirst: 10),
                false),
            "GX-ARRIVAL-DEADLINE-FAIL" => new CaseData(
                CreateGraph(["A", "B"], Edge(11, "A", "B", 11)),
                "B",
                CreateRequest(arrival: 10),
                false),
            "GX-JOURNEY-HOP-DOM" => new CaseData(
                CreateGraph(
                    ["A", "X", "B", "D"],
                    Edge(11, "A", "B", 3),
                    Edge(12, "A", "X", 1),
                    Edge(13, "X", "B", 1),
                    Edge(14, "B", "D", 1, start: 10, end: 11)),
                "D",
                CreateRequest(arrival: 20),
                true,
                Arrival: 11,
                Hops: 2),
            "GX-NONFIFO-NOWAIT" => new CaseData(
                NonFifo(true),
                "D",
                CreateRequest(wait: GraphJourneyWaitMode.Forbidden, arrival: 30),
                true,
                Arrival: 11,
                Hops: 3),
            _ => null,
        };
    }

    private static JourneyOracleGraph CreateGraph(
        IReadOnlyList<string> names,
        params JourneyOracleEdge[] edges
    )
    {
        var nodes = new JourneyOracleNode[names.Count];

        for (var index = 0; index < nodes.Length; index++)
        {
            nodes[index] = new JourneyOracleNode(names[index]);
        }

        return new JourneyOracleGraph(nodes, edges);
    }
}
