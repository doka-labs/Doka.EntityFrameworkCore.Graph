namespace Doka.Graph.Tests;

/// <summary>Guards exact whole-family simulation without CPU- or wall-clock-dependent thresholds.</summary>
public sealed class GraphJourneyIntervalDominanceTests
{
    /// <summary>Minute-scale profile families must not enumerate already dominated departure ticks.</summary>
    [Theory]
    [InlineData(1, false, true, false)]
    [InlineData(2, false, true, false)]
    [InlineData(60, false, true, false)]
    [InlineData(1, true, true, false)]
    [InlineData(1, false, false, false)]
    [InlineData(1, true, false, false)]
    [InlineData(1, false, false, true)]
    public async Task ExecuteAsync_UnrestrictedWaiting_ClosesDominatedProfileFamilies(
        int scale,
        bool parallel,
        bool deadline,
        bool connectionWait
    )
    {
        // Arrange
        var ready = new DateTime(
            2030,
            1,
            1,
            8,
            0,
            0,
            DateTimeKind.Utc);

        var edges = DominatedProfileEdges(ready, scale, parallel, connectionWait);

        var source = new GraphJourneyReadSourceFixture<string>([Node("S"), Node("V"), Node("T")], edges);

        var request = new GraphJourneyRequest(
            ready,
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.EarliestArrival,
            latestArrival: deadline
                ? ready.AddHours(scale)
                : null);

        var diagnostics = new GraphJourneyDiagnostics();

        // Act
        var result =
            await new GraphJourneyTraversal<string, string, int>(source, diagnostics: diagnostics).ExecuteAsync(
                "S",
                "T",
                request,
                GraphTraversalDirection.Forward,

                // WHY: A deterministic examination budget detects tick enumeration without timing the CPU.
                new GraphQueryOptions
                {
                    MaxExaminedTransitions = 256,
                    MaxRetainedSearchStates = 1024,
                },
                TestContext.Current.CancellationToken);

        // Assert
        var journey = Assert.IsType<GraphJourney<string, string, int>>(result.Journey);
        Assert.Equal(
            ready.AddMinutes(
                connectionWait
                    ? 7
                    : 4 * scale),
            journey.ArrivalUtc);

        Assert.Equal(ready, journey.FirstDepartureUtc);
        Assert.Equal(
            connectionWait
                ? TimeSpan.FromMinutes(3)
                : TimeSpan.Zero,
            journey.TotalWaiting);

        Assert.Equal(2, journey.Count);
        Assert.True(
            parallel
                ? journey[0].Edge.Key is 11 or 14
                : journey[0].Edge.Key == 11);

        Assert.Equal(12, journey[1].Edge.Key);
        Assert.False(source.IsTimeTranslationInvariant);
        Assert.False(diagnostics.TranslationUsed);
        Assert.InRange(diagnostics.Generated, 2, 16);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.False(source.ReaderOpen);
    }

    private static List<JourneyTestEdge<string>> DominatedProfileEdges(
        DateTime ready,
        int scale,
        bool parallel,
        bool connectionWait
    )
    {
        List<JourneyTestEdge<string>> edges =
        [
            Profile(11, "S", "V", TimeSpan.FromMinutes(2 * scale)),
            Profile(12, "V", "T", TimeSpan.FromMinutes(2 * scale)),
            Profile(13, "S", "T", TimeSpan.FromMinutes(10 * scale)),
        ];

        if (parallel)
        {
            edges.Insert(1, Profile(14, "S", "V", TimeSpan.FromMinutes(2 * scale)));
        }

        if (connectionWait)
        {
            edges[1] = edges[1] with
            {
                Availability = new JourneyLiteralAvailability(
                [
                    new GraphJourneyTemporalRange(
                        ready.AddMinutes(5)
                            .Ticks,
                        null),
                ]),
            };
        }

        return edges;
    }

    /// <summary>
    /// Independent finite enumeration retains wait budgets, distinct clocks, gaps and affine interiors.
    /// </summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [InlineData(5, false)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    [InlineData(6, true)]
    [InlineData(7, false)]
    [InlineData(7, true)]
    [InlineData(8, false)]
    [InlineData(8, true)]
    [InlineData(9, false)]
    [InlineData(9, true)]
    [InlineData(10, false)]
    [InlineData(10, true)]
    [InlineData(11, false)]
    [InlineData(11, true)]
    [InlineData(12, false)]
    [InlineData(12, true)]
    public async Task ExecuteAsync_QualifiedFamiliesAndReference_MatchTheIndependentOracle(
        int control,
        bool reduce
    )
    {
        // Arrange
        var graph = OracleGraph(control);
        var request = new GraphJourneyRequest(
            new DateTime(0, DateTimeKind.Utc),
            GraphJourneyStartMode.AtOrAfter,
            control == 9
                ? GraphJourneyWaitMode.Forbidden
                : GraphJourneyWaitMode.Allowed,
            control == 6
                ? GraphJourneyObjective.Fastest
                : GraphJourneyObjective.EarliestArrival,
            maximumWaitPerVisit: control == 3
                ? TimeSpan.FromTicks(2)
                : null,
            maximumTotalWait: control switch
            {
                1 => TimeSpan.Zero,
                2 => TimeSpan.FromTicks(2),
                12 => TimeSpan.FromTicks(1),
                _ => null,
            },
            latestArrival: new DateTime(10, DateTimeKind.Utc));

        var expected = GraphJourneyOracle.Solve(graph, "S", "T", request);
        var source = GraphJourneyOracle.CreateSource(graph);

        // Act
        var result = await new GraphJourneyTraversal<string, string, int>(
            source,
            reductions: reduce
                ? GraphJourneyReduction.R2
                : GraphJourneyReduction.None).ExecuteAsync(
            "S",
            "T",
            request,
            GraphTraversalDirection.Forward,
            new GraphQueryOptions { MaxRetainedSearchStates = 100_000 },
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected is not null, result.Exists);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);

        if (expected is not null)
        {
            var journey = Assert.IsType<GraphJourney<string, string, int>>(result.Journey);
            GraphJourneyWitnessOracle.AssertOptimal(graph, "S", "T", request, expected, journey);
        }
    }

    private static JourneyOracleGraph OracleGraph(
        int control
    )
    {
        var duration = control switch
        {
            7 => new JourneyOracleSection(new JourneyOracleWindow(0, 7), 12, -2, 1),
            8 or 12 => new JourneyOracleSection(new JourneyOracleWindow(0, 7), 6, -1, 2),
            11 => new JourneyOracleSection(new JourneyOracleWindow(0, 7), 0, 1, 2),
            _ => new JourneyOracleSection(new JourneyOracleWindow(0, 7), 2, 0, 1),
        };

        var via = new JourneyOracleNode(
            "V",
            Availability: control == 5
                ? [new JourneyOracleWindow(0, 4), new JourneyOracleWindow(5, 11)]
                : null,
            MinimumTransferTicks: control == 10
                ? 2
                : null,
            MaximumStayTicks: control == 4
                ? 2
                : null);

        List<JourneyOracleEdge> edges =
        [
            new(11, "S", "V", [new JourneyOracleWindow(0, 7)], [duration]),
            new(14, "S", "V", [new JourneyOracleWindow(0, 7)], [duration]),
            new(
                12,
                "V",
                "T",
                [new JourneyOracleWindow(6, 10)],
                [new JourneyOracleSection(new JourneyOracleWindow(6, 10), 1, 0, 1)]),
        ];

        if (control is 0 or 10)
        {
            edges.Add(
                new JourneyOracleEdge(
                    13,
                    "S",
                    "T",
                    [new JourneyOracleWindow(0, 2)],
                    [new JourneyOracleSection(new JourneyOracleWindow(0, 2), 7, 0, 1)]));
        }

        return new JourneyOracleGraph([new JourneyOracleNode("S"), via, new JourneyOracleNode("T")], edges);
    }

    private static JourneyTestEdge<string> Profile(
        int key,
        string source,
        string target,
        TimeSpan duration
    ) => new(
        key,
        source,
        target,
        DurationSource: new JourneyLiteralDurations(
        [
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(null, null),
                GraphDurationArithmetic.Constant(duration),
                BigInteger.Zero),
        ]));

    private static GraphJourneyNodeFacts<string> Node(
        string key
    ) => GraphJourneyReadSourceFixture<string>.Node(key);
}
