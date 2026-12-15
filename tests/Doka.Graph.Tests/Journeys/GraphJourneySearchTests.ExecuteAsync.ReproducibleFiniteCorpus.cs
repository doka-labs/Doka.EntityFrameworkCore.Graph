namespace Doka.Graph.Tests;

public sealed partial class GraphJourneySearchTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(5, true)]
    public async Task ExecuteAsync_ReproducibleFiniteCorpus_MatchesTheIndependentFullStateOracle(
        int seed,
        bool fastest
    )
    {
        // Arrange
        var graph = Corpus(seed);
        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            seed % 2 == 0
                ? GraphJourneyWaitMode.Allowed
                : GraphJourneyWaitMode.Forbidden,
            fastest
                ? GraphJourneyObjective.Fastest
                : GraphJourneyObjective.EarliestArrival,
            maximumWaitPerVisit: seed % 3 == 0
                ? TimeSpan.FromTicks(1)
                : null,
            maximumTotalWait: seed % 3 == 1
                ? TimeSpan.FromTicks(2)
                : null);

        var expected = GraphJourneyOracle.Solve(graph, "S", "T", request);
        var source = GraphJourneyOracle.CreateSource(graph);

        // Act
        var actual = await new GraphJourneyTraversal<string, string, int>(source).ExecuteAsync(
            "S",
            "T",
            request,
            options: Measured(),
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected is not null, actual.Exists);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.False(source.ReaderOpen);

        if (expected is not null)
        {
            Assert.NotNull(actual.Journey);
            GraphJourneyWitnessOracle.AssertOptimal(graph, "S", "T", request, expected, actual.Journey);
        }
    }

    [Fact]
    public async Task ExecuteAsync_AZeroTime_ReturnIsAnOrdinaryVisitAndDoesNotMergeWithTheVirtualInitialCondition()
    {
        // Arrange
        var graph = Graph(
        [
            Constant(11, "S", "V", 0, 0, 1), Constant(12, "V", "S", 0, 0, 1),
            Constant(13, "S", "T", 0, 1, 2),
        ]);

        var request = Request(GraphJourneyObjective.EarliestArrival, exact: true);
        var source = GraphJourneyOracle.CreateSource(graph);

        // Act
        var actual = await new GraphJourneyTraversal<string, string, int>(source).ExecuteAsync(
            "S",
            "T",
            request,
            options: Measured(),
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(actual.Journey);
        Assert.Equal(1, actual.Journey.ArrivalUtc.Ticks);
        Assert.Equal(3, actual.Journey.Count);
        Assert.Equal(1, actual.Journey.TotalWaiting.Ticks);
        GraphJourneyWitnessOracle.AssertValid(graph, "S", "T", request, actual.Journey);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_PositiveRepeats_RemainUsefulWhileAnUnreachableResidueClassIsClosed(
        bool reachable
    )
    {
        // Arrange
        var opening = reachable
            ? 4
            : 3;

        var graph = Graph(
        [
            Constant(11, "S", "V", 0, 0, 1), Constant(12, "V", "V", 2, 0, 8),
            Constant(13, "V", "T", 0, opening, opening + 1),
        ]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.EarliestArrival);

        var expected = GraphJourneyOracle.Solve(graph, "S", "T", request);
        var source = GraphJourneyOracle.CreateSource(graph);

        // Act
        var actual = await new GraphJourneyTraversal<string, string, int>(source).ExecuteAsync(
            "S",
            "T",
            request,
            options: Measured(),
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(reachable, actual.Exists);
        Assert.Equal(expected is not null, actual.Exists);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);

        if (reachable)
        {
            Assert.NotNull(actual.Journey);
            Assert.Equal(4, actual.Journey.ArrivalUtc.Ticks);
            Assert.Equal(4, actual.Journey.Count);
            Assert.Equal(12, actual.Journey[1].Edge.Key);
            Assert.Equal(12, actual.Journey[2].Edge.Key);
            GraphJourneyWitnessOracle.AssertValid(graph, "S", "T", request, actual.Journey);
        }
    }

    [Fact]
    public async Task ExecuteAsync_Total_WaitAndFirstDepartureTradeoffsRemainIndependentFutureContext()
    {
        // Arrange
        var graph = new JourneyOracleGraph(
            [
                new JourneyOracleNode("S"), new JourneyOracleNode("X"), new JourneyOracleNode("Y"),
                new JourneyOracleNode("V"), new JourneyOracleNode("T"),
            ],
            [
                Constant(11, "S", "X", 1, 5, 6), Constant(12, "X", "V", 0, 10, 11),
                Constant(13, "S", "Y", 5, 0, 1), Constant(14, "Y", "V", 5, 5, 6),
                Constant(15, "V", "T", 0, 11, 12),
            ]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Fastest,
            maximumTotalWait: TimeSpan.FromTicks(4));

        var expected = GraphJourneyOracle.Solve(graph, "S", "T", request);
        var source = GraphJourneyOracle.CreateSource(graph);

        // Act
        var actual = await new GraphJourneyTraversal<string, string, int>(source).ExecuteAsync(
            "S",
            "T",
            request,
            options: Measured(),
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(expected);
        Assert.NotNull(actual.Journey);
        Assert.Equal(0, actual.Journey.FirstDepartureUtc?.Ticks);
        Assert.Equal(11, actual.Journey.Duration.Ticks);
        Assert.Equal(1, actual.Journey.TotalWaiting.Ticks);
        GraphJourneyWitnessOracle.AssertOptimal(graph, "S", "T", request, expected, actual.Journey);
    }

    [Fact]
    public async Task ExecuteAsync_LaterAbsoluteFastestDemand_DoesNotHideTheEarlierUsefulWindow()
    {
        // Arrange
        var graph = Graph(
        [
            Constant(11, "S", "V", 2, 0, 1), Constant(12, "S", "V", 1, 100, 101),
            new JourneyOracleEdge(
                13,
                "V",
                "T",
                [new JourneyOracleWindow(3, 4), new JourneyOracleWindow(105, 106)],
                [
                    new JourneyOracleSection(new JourneyOracleWindow(3, 4), 0, 0, 1),
                    new JourneyOracleSection(new JourneyOracleWindow(105, 106), 0, 0, 1),
                ]),
        ]);

        var request = Request(GraphJourneyObjective.Fastest);
        var expected = GraphJourneyOracle.Solve(graph, "S", "T", request);
        var source = GraphJourneyOracle.CreateSource(graph);

        // Act
        var actual = await new GraphJourneyTraversal<string, string, int>(source).ExecuteAsync(
            "S",
            "T",
            request,
            options: Measured(),
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(expected);
        Assert.NotNull(actual.Journey);
        Assert.Equal(3, actual.Journey.Duration.Ticks);
        Assert.Equal(3, actual.Journey.ArrivalUtc.Ticks);
        GraphJourneyWitnessOracle.AssertOptimal(graph, "S", "T", request, expected, actual.Journey);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_InteriorAffineDeparture_IsRequiredByANoWaitConnection(
        bool fastest
    )
    {
        // Arrange
        var graph = Graph(
        [
            new JourneyOracleEdge(
                11,
                "S",
                "V",
                [new JourneyOracleWindow(0, 10)],
                [new JourneyOracleSection(new JourneyOracleWindow(0, 10), 20, 1, 2)]),
            Constant(12, "V", "T", 0, 16, 17),
        ]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Forbidden,
            fastest
                ? GraphJourneyObjective.Fastest
                : GraphJourneyObjective.EarliestArrival);

        var expected = GraphJourneyOracle.Solve(graph, "S", "T", request);
        var source = GraphJourneyOracle.CreateSource(graph);

        // Act
        var actual = await new GraphJourneyTraversal<string, string, int>(source).ExecuteAsync(
            "S",
            "T",
            request,
            options: Measured(),
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(expected);
        Assert.NotNull(actual.Journey);
        Assert.Equal(4, actual.Journey.FirstDepartureUtc?.Ticks);
        Assert.Equal(16, actual.Journey.ArrivalUtc.Ticks);
        GraphJourneyWitnessOracle.AssertOptimal(graph, "S", "T", request, expected, actual.Journey);
    }

    [Fact]
    public async Task ExecuteAsync_AnUnreadOriginal_CanImproveTheFirstDiscoveredTarget()
    {
        // Arrange
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [
                new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(10)),
                new JourneyTestEdge<string>(12, "S", "T", TimeSpan.FromTicks(1)),
            ],
            new GraphRules(GraphKind.Directed, isMultigraph: true)) { BatchSize = 1 };

        var request = Request(GraphJourneyObjective.EarliestArrival, exact: true);

        // Act
        var result = await new GraphJourneyTraversal<string, string, int>(source).ExecuteAsync(
            "S",
            "T",
            request,
            options: Measured(),
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(result.Journey);
        Assert.Equal(1, result.Journey.ArrivalUtc.Ticks);
        Assert.Equal(12, result.Journey[0].Edge.Key);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.True(source.JourneyReadCalls >= 3);
    }

    [Fact]
    public async Task ExecuteAsync_EarlierIntermediateArrival_DoesNotOverrideTheGlobalHopTie()
    {
        // Arrange
        var graph = new JourneyOracleGraph(
            [
                new JourneyOracleNode("S"), new JourneyOracleNode("X"), new JourneyOracleNode("Y"),
                new JourneyOracleNode("V"), new JourneyOracleNode("T"),
            ],
            [
                Constant(11, "S", "X", 0, 0, 1), Constant(12, "X", "Y", 0, 0, 1),
                Constant(13, "Y", "V", 0, 0, 1), Constant(14, "S", "V", 5, 0, 1),
                Constant(15, "V", "T", 1, 6, 7),
            ]);

        var request = Request(GraphJourneyObjective.EarliestArrival, exact: true);
        var expected = GraphJourneyOracle.Solve(graph, "S", "T", request);
        var source = GraphJourneyOracle.CreateSource(graph);

        // Act
        var actual = await new GraphJourneyTraversal<string, string, int>(source).ExecuteAsync(
            "S",
            "T",
            request,
            options: Measured(),
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(expected);
        Assert.NotNull(actual.Journey);
        Assert.Equal(7, actual.Journey.ArrivalUtc.Ticks);
        Assert.Equal(2, actual.Journey.Count);
        Assert.Equal(14, actual.Journey[0].Edge.Key);
        GraphJourneyWitnessOracle.AssertOptimal(graph, "S", "T", request, expected, actual.Journey);
    }

    [Theory]
    [InlineData(GraphJourneyObjective.Existence, (int)GraphJourneyReduction.None)]
    [InlineData(GraphJourneyObjective.Any, (int)GraphJourneyReduction.None)]
    [InlineData(GraphJourneyObjective.Existence, (int)GraphJourneyReduction.All)]
    [InlineData(GraphJourneyObjective.Any, (int)GraphJourneyReduction.All)]
    public async Task ExecuteAsync_AnUnoptimizedProof_DoesNotEnumerateDayTicksOfAlternativeFirstDepartures(
        GraphJourneyObjective objective,
        int reductionValue
    )
    {
        // Arrange
        var reductions = (GraphJourneyReduction)reductionValue;
        var day = TimeSpan.FromDays(1);
        var source = new GraphJourneyReadSourceFixture<string>(
            [
                Node("S"), Node("V"), Node("T"),
                GraphJourneyReadSourceFixture<string>.Node(
                    "X",
                    new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 1)])),
            ],
            [new JourneyTestEdge<string>(11, "S", "V", day), new JourneyTestEdge<string>(12, "V", "T", day)]);

        var diagnostics = new GraphJourneyDiagnostics();
        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            objective);

        // Act
        var result =
            await new GraphJourneyTraversal<string, string, int>(
                source,
                reductions: reductions,
                diagnostics: diagnostics).ExecuteAsync(
                "S",
                "T",
                request,
                options: new GraphQueryOptions
                {
                    MaxExaminedTransitions = 20,
                    MaxRetainedSearchStates = 1024,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(source.IsTimeTranslationInvariant);
        Assert.False(diagnostics.TranslationUsed);
        Assert.True(result.Exists);
        Assert.False(result.IsOptimal);
        Assert.InRange(source.LastExecution!.ExaminedTransitions!.Value, 2, 20);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);

        if (objective is GraphJourneyObjective.Any)
        {
            Assert.NotNull(result.Journey);
            Assert.Equal(2, result.Journey.Count);
            Assert.Equal(11, result.Journey[0].Edge.Key);
            Assert.Equal(12, result.Journey[1].Edge.Key);
            Assert.Equal(2 * day.Ticks, result.Journey.Duration.Ticks);
            Assert.Equal(TimeSpan.Zero, result.Journey.TotalWaiting);
        }
        else
        {
            Assert.Null(result.Journey);
        }
    }
}
