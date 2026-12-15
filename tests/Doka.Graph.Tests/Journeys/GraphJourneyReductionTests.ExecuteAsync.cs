namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyReductionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_R2AloneAndTheConservativeEngine_AgreeWithTheIndependentOracle(
        bool reduced
    )
    {
        // Arrange
        var graph = new JourneyOracleGraph(
            [new JourneyOracleNode("S"), new JourneyOracleNode("V"), new JourneyOracleNode("T")],
            [
                Constant(11, "S", "V", 1, 0, 1), Constant(12, "S", "V", 2, 0, 1),
                Constant(13, "V", "T", 1, 5, 6),
            ]);

        var request = Exact(GraphJourneyObjective.EarliestArrival);
        var expected = GraphJourneyOracle.Solve(graph, "S", "T", request);
        var source = GraphJourneyOracle.CreateSource(graph);
        var diagnostics = new GraphJourneyDiagnostics();

        // Act
        var result = await new GraphJourneyTraversal<string, string, int>(
            source,
            reductions: reduced
                ? GraphJourneyReduction.R2
                : GraphJourneyReduction.None,
            diagnostics: diagnostics).ExecuteAsync(
            "S",
            "T",
            request,
            options: Measured(),
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(expected);
        Assert.NotNull(result.Journey);
        Assert.Equal(
            reduced
                ? 2
                : 3,
            diagnostics.Expanded);

        GraphJourneyWitnessOracle.AssertOptimal(graph, "S", "T", request, expected, result.Journey);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ExecuteAsync_R3BothExactAndRoundedPlateaus_MatchTheIndependentOracle(
        bool rounded,
        bool reduced
    )
    {
        // Arrange
        var graph = new JourneyOracleGraph(
            [
                new JourneyOracleNode("S"), new JourneyOracleNode("V"), new JourneyOracleNode("U"),
                new JourneyOracleNode("T"),
            ],
            [
                Constant(11, "S", "V", 0, 0, 1),
                new JourneyOracleEdge(
                    12,
                    "V",
                    "U",
                    [new JourneyOracleWindow(0, 6)],
                    [
                        new JourneyOracleSection(
                            new JourneyOracleWindow(0, 6),
                            rounded
                                ? 12
                                : 10,
                            -1,
                            rounded
                                ? 2
                                : 1),
                    ]),
                Constant(13, "U", "T", 0, 11, 12),
            ]);

        var request = Exact(GraphJourneyObjective.EarliestArrival);
        var expected = GraphJourneyOracle.Solve(graph, "S", "T", request);
        var source = GraphJourneyOracle.CreateSource(graph);
        var diagnostics = new GraphJourneyDiagnostics();

        // Act
        var result = await new GraphJourneyTraversal<string, string, int>(
            source,
            reductions: reduced
                ? GraphJourneyReduction.R3
                : GraphJourneyReduction.None,
            diagnostics: diagnostics).ExecuteAsync(
            "S",
            "T",
            request,
            options: Measured(),
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(expected);
        Assert.NotNull(result.Journey);
        Assert.Equal(reduced, diagnostics.Plateaus > 0);
        GraphJourneyWitnessOracle.AssertOptimal(graph, "S", "T", request, expected, result.Journey);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task ExecuteAsync_R3_DoesNotCollapseFlexibleFirstDeparturesWithDifferentFastestClocks()
    {
        // Arrange
        var graph = new JourneyOracleGraph(
            [new JourneyOracleNode("S"), new JourneyOracleNode("T")],
            [
                new JourneyOracleEdge(
                    11,
                    "S",
                    "T",
                    [new JourneyOracleWindow(0, 6)],
                    [new JourneyOracleSection(new JourneyOracleWindow(0, 6), 10, -1, 1)]),
            ]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Fastest);

        var expected = GraphJourneyOracle.Solve(graph, "S", "T", request);
        var source = GraphJourneyOracle.CreateSource(graph);
        var diagnostics = new GraphJourneyDiagnostics();

        // Act
        var result =
            await new GraphJourneyTraversal<string, string, int>(
                source,
                reductions: GraphJourneyReduction.R3,
                diagnostics: diagnostics).ExecuteAsync(
                "S",
                "T",
                request,
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(expected);
        Assert.NotNull(result.Journey);
        Assert.Equal(5, result.Journey.FirstDepartureUtc?.Ticks);
        Assert.Equal(5, result.Journey.Duration.Ticks);
        Assert.Equal(0, diagnostics.Plateaus);
        GraphJourneyWitnessOracle.AssertOptimal(graph, "S", "T", request, expected, result.Journey);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_R4_ConsumesTheWholeCertificateForTheUnboundedConstantTwoEdgeCase(
        bool waiting
    )
    {
        // Arrange
        var source = new GraphJourneyReadSourceFixture<string>(
            [
                Node("S"),
                GraphJourneyReadSourceFixture<string>.Node(
                    "V",
                    minimumTransfer: waiting
                        ? TimeSpan.FromTicks(3)
                        : null),
                Node("T"),
            ],
            [
                new JourneyTestEdge<string>(11, "S", "V", TimeSpan.FromTicks(1)),
                new JourneyTestEdge<string>(12, "V", "T", TimeSpan.FromTicks(1)),
            ]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            waiting
                ? GraphJourneyWaitMode.Allowed
                : GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.Fastest,
            maximumWaitPerVisit: TimeSpan.FromTicks(3),
            maximumTotalWait: TimeSpan.FromTicks(3),
            latestFirstDeparture: Utc(0),
            latestArrival: Utc(5));

        var diagnostics = new GraphJourneyDiagnostics();

        // Act
        var result =
            await new GraphJourneyTraversal<string, string, int>(
                source,
                reductions: GraphJourneyReduction.R4,
                diagnostics: diagnostics).ExecuteAsync(
                "S",
                "T",
                request,
                options: new GraphQueryOptions
                {
                    MaxExaminedTransitions = 2,
                    MaxRetainedSearchStates = 128,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(source.IsTimeTranslationInvariant);
        Assert.True(diagnostics.TranslationUsed);
        Assert.Equal(1, diagnostics.Seeds);
        Assert.NotNull(result.Journey);
        Assert.Equal(
            waiting
                ? 5
                : 2,
            result.Journey.Duration.Ticks);

        Assert.Equal(
            waiting
                ? 3
                : 0,
            result.Journey.TotalWaiting.Ticks);

        Assert.Equal(2, result.Journey.Count);
        Assert.Equal(2, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
    }

    [Fact]
    public async Task ExecuteAsync_R4WithoutAnyDeadline_AvoidsEnumeratingTheFlexibleFirstStartAxis()
    {
        // Arrange
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("V"), Node("T")],
            [
                new JourneyTestEdge<string>(11, "S", "V", TimeSpan.FromTicks(1)),
                new JourneyTestEdge<string>(12, "V", "T", TimeSpan.FromTicks(1)),
            ]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.Fastest);

        var diagnostics = new GraphJourneyDiagnostics();

        // Act
        var result =
            await new GraphJourneyTraversal<string, string, int>(
                source,
                reductions: GraphJourneyReduction.R4,
                diagnostics: diagnostics).ExecuteAsync(
                "S",
                "T",
                request,
                options: new GraphQueryOptions
                {
                    MaxExaminedTransitions = 2,
                    MaxRetainedSearchStates = 128,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(result.Journey);
        Assert.Equal(2, result.Journey.Duration.Ticks);
        Assert.Equal(2, result.Journey.Count);
        Assert.True(diagnostics.TranslationUsed);
        Assert.Equal(2, diagnostics.Generated);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }
}
