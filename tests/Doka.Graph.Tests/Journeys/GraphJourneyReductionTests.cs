namespace Doka.Graph.Tests;

public sealed class GraphJourneyReductionTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    public void R1RequiresEveryRelevantParetoDimension(
        int control,
        bool expected
    )
    {
        // Arrange
        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Fastest,
            maximumTotalWait: TimeSpan.FromTicks(5));

        var left = Witness(
            control == 4
                ? 9
                : 10,
            control == 3
                ? 0
                : 5,
            control == 1
                ? 2
                : 0,
            control == 2
                ? 4
                : 2);

        // Act
        var result = GraphJourneyDominance.Dominates(
            in left,
            10,
            5,
            1,
            3,
            request,
            GraphJourneyReduction.R1,
            false,
            true);

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(6, false)]
    [InlineData(7, false)]
    public void R2RequiresTheFullWaitWindowFirstDepartureAndHopImitationProof(
        int control,
        bool expected
    )
    {
        // Arrange
        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            control == 1
                ? GraphJourneyWaitMode.Forbidden
                : GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Fastest,
            maximumWaitPerVisit: control == 2
                ? TimeSpan.FromTicks(1)
                : null,
            maximumTotalWait: TimeSpan.FromTicks(5));

        var left = Witness(
            1,
            0,
            control == 6
                ? 1
                : 0,
            control == 7
                ? 4
                : 2,
            localMaximum: control == 3
                ? 1
                : null);

        // Act
        var result = GraphJourneyDominance.Dominates(
            in left,
            2,
            control == 5
                ? 1
                : 0,
            1,
            3,
            request,
            GraphJourneyReduction.R2,
            false,
            control != 4);

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task R2AloneAndTheConservativeEngineAgreeWithTheIndependentOracle(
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
                diagnostics: diagnostics)
            .ExecuteAsync(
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
    public async Task R3BothExactAndRoundedPlateausMatchTheIndependentOracle(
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
                diagnostics: diagnostics)
            .ExecuteAsync(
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
    public async Task R3DoesNotCollapseFlexibleFirstDeparturesWithDifferentFastestClocks()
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
        var result = await new GraphJourneyTraversal<string, string, int>(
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
    public async Task R4ConsumesTheWholeCertificateForTheUnboundedConstantTwoEdgeCase(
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
        var result = await new GraphJourneyTraversal<string, string, int>(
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
    public async Task R4WithoutAnyDeadlineAvoidsEnumeratingTheFlexibleFirstStartAxis()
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
        var result = await new GraphJourneyTraversal<string, string, int>(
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void R4RequiresItsCertificateAndRetainsElapsedHopAndWaitTradeoffs(
        bool certified
    )
    {
        // Arrange
        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Fastest,
            maximumTotalWait: TimeSpan.FromTicks(8));

        var worseElapsed = Witness(5, 0, 0, 1);
        var worseHops = Witness(5, 4, 0, 3);
        var worseWait = Witness(5, 3, 1, 2);
        var good = Witness(5, 4, 0, 1);

        // Act
        var elapsed = GraphJourneyDominance.Dominates(
            in worseElapsed,
            6,
            5,
            1,
            2,
            request,
            GraphJourneyReduction.R4,
            certified,
            true);

        var hops = GraphJourneyDominance.Dominates(
            in worseHops,
            6,
            5,
            1,
            2,
            request,
            GraphJourneyReduction.R4,
            certified,
            true);

        var wait = GraphJourneyDominance.Dominates(
            in worseWait,
            6,
            4,
            0,
            2,
            request,
            GraphJourneyReduction.R4,
            certified,
            true);

        var dominates = GraphJourneyDominance.Dominates(
            in good,
            6,
            5,
            1,
            2,
            request,
            GraphJourneyReduction.R4,
            certified,
            true);

        // Assert
        Assert.False(elapsed);
        Assert.False(hops);
        Assert.False(wait);
        Assert.Equal(certified, dominates);
    }

    private static GraphJourneyWitness<string, int> Witness(
        long arrival,
        long first,
        long waiting,
        long hops,
        long? localMaximum = null
    )
        => new(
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
    )
        => new(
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
    )
        => new(Utc(0), GraphJourneyStartMode.Exact, GraphJourneyWaitMode.Allowed, objective);

    private static GraphQueryOptions Measured() => new() { MaxRetainedSearchStates = 100_000 };

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);
}
