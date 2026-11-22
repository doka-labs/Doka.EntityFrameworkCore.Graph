namespace Doka.Graph.Tests;

public sealed class GraphJourneySearchTests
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
        var result = await new GraphJourneyTraversal<string, string, int>(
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

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task ExploreAsync_ACheaperFuturePiece_RemainsAProofObligationAcrossTheAllowedOrdinaryPrerequisite(
        long work,
        bool complete
    )
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var target = new JourneyLiteralAvailability(
        [
            new GraphJourneyTemporalRange(0, 101),
            new GraphJourneyTemporalRange((BigInteger)maximum + 1, (BigInteger)maximum + 11),
        ]);

        var duration = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(0, 2),
                new GraphDurationFunction(100, maximum - 100, 1),
                0),
            new GraphDurationContribution(new GraphJourneyTemporalRange(2, 3), new GraphDurationFunction(0, 0, 1), 2),
        ]);

        var source = new GraphJourneyReadSourceFixture<string>(
            [
                Node("S"),
                GraphJourneyReadSourceFixture<string>.Node("T", target),
            ],
            [
                new JourneyTestEdge<string>(
                    11,
                    "S",
                    "T",
                    DurationSource: duration,
                    Availability: new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 3)])),
            ]);

        var request = Request(GraphJourneyObjective.EarliestArrival);

        // Act
        var result = await new GraphJourneyTraversal<string, string, int>(
            source,
            reductions: GraphJourneyReduction.None).ExploreAsync(
            "S",
            "T",
            request,
            options: new GraphQueryOptions
            {
                MaxExaminedTransitions = work,
                MaxRetainedSearchStates = 512,
            },
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(complete, result.IsComplete);
        Assert.Equal(work, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Equal(0, target.LiveCursors);
        Assert.Equal(0, duration.LiveCursors);
        Assert.Equal(work, target.OpenCalls);

        if (complete)
        {
            Assert.NotNull(result.Result);
            Assert.NotNull(result.Result.Journey);
            Assert.Equal(2, result.Result.Journey.ArrivalUtc.Ticks);
            Assert.Equal(2, result.Result.Journey.FirstDepartureUtc?.Ticks);
            Assert.Equal(TimeSpan.Zero, result.Result.Journey.Duration);
        }
        else
        {
            Assert.Null(result.Result);
            Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
        }
    }

    [Theory]
    [InlineData(GraphJourneyObjective.Any)]
    [InlineData(GraphJourneyObjective.Existence)]
    public async Task ExecuteAsync_CachedRejectedTargetFrames_YieldToAnOrdinarySiblingWithoutDrainingTheirList(
        GraphJourneyObjective objective
    )
    {
        // Arrange
        var target = new JourneyRejectedTargetSource();
        var source = new GraphJourneyReadSourceFixture<string>(
            [
                Node("S"),
                GraphJourneyReadSourceFixture<string>.Node("V", target), Node("T"),
            ],
            [
                new JourneyTestEdge<string>(11, "S", "V", TimeSpan.FromTicks(1)),
                new JourneyTestEdge<string>(12, "S", "T", TimeSpan.Zero),
            ]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            objective);

        // Act
        var result = await new GraphJourneyTraversal<string, string, int>(source).ExecuteAsync(
            "S",
            "T",
            request,
            options: new GraphQueryOptions
            {
                MaxExaminedTransitions = 3,
                MaxRetainedSearchStates = 1024,
            },
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.Exists);
        Assert.Equal(1, target.ReadCalls);
        Assert.InRange(source.LastExecution!.ExaminedTransitions!.Value, 2, 3);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Equal(0, target.LiveCursors);
        Assert.Equal(2, source.JourneyInspectCalls);

        if (objective is GraphJourneyObjective.Any)
        {
            Assert.NotNull(result.Journey);
            var journeyStep = Assert.Single(result.Journey);
            Assert.Equal(12, journeyStep.Edge.Key);
        }
        else
        {
            Assert.Null(result.Journey);
        }
    }

    [Theory]
    [InlineData(false, 1, true)]
    [InlineData(true, 1, false)]
    [InlineData(true, 2, true)]
    public async Task ExploreAsync_APreparedTargetInterval_CompetesWithTheActualUnorderedResidualSourceBound(
        bool reversed,
        long work,
        bool complete
    )
    {
        // Arrange
        GraphJourneyTemporalRange[] windows = reversed
            ? [new GraphJourneyTemporalRange(3, 4), new GraphJourneyTemporalRange(1, 2)]
            : [new GraphJourneyTemporalRange(1, 2), new GraphJourneyTemporalRange(3, 4)];

        var availability = new JourneyLiteralAvailability(windows);
        var source = new GraphJourneyReadSourceFixture<string>(
            [
                Node("S"),
                GraphJourneyReadSourceFixture<string>.Node("T", availability),
            ],
            [
                new JourneyTestEdge<string>(
                    11,
                    "S",
                    "T",
                    TimeSpan.Zero,
                    Availability: new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 4)])),
            ]);

        var request = Request(GraphJourneyObjective.EarliestArrival);

        // Act
        var result = await new GraphJourneyTraversal<string, string, int>(
            source,
            reductions: GraphJourneyReduction.None).ExploreAsync(
            "S",
            "T",
            request,
            options: new GraphQueryOptions
            {
                MaxExaminedTransitions = work,
                MaxRetainedSearchStates = 256,
            },
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.Equal(0, availability.LiveCursors);
        Assert.Equal(work, source.LastExecution.ExaminedTransitions);
        Assert.Equal(complete, result.IsComplete);

        if (complete)
        {
            Assert.NotNull(result.Result);
            Assert.True(result.Result.IsOptimal);
            Assert.NotNull(result.Result.Journey);
            var journeyStep = Assert.Single(result.Result.Journey);
            Assert.Equal(1, result.Result.Journey.ArrivalUtc.Ticks);
            Assert.Equal(1, result.Result.Journey.FirstDepartureUtc?.Ticks);
            Assert.Equal(TimeSpan.Zero, result.Result.Journey.Duration);
            Assert.Equal(11, journeyStep.Edge.Key);
        }
        else
        {
            Assert.Null(result.Result);
            Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
        }
    }

    private static JourneyOracleGraph Corpus(
        int seed
    )
    {
        JourneyOracleWindow[] lifetime = [new(0, 7)];
        var nodes = new JourneyOracleNode[]
        {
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
        };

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

/// <summary>Supplies bounded rejected domains for actual scheduling and ownership-turn controls.</summary>
internal sealed class JourneyRejectedTargetSource : IGraphJourneyAvailabilitySource
{
    private readonly int _rowCount;

    internal JourneyRejectedTargetSource(
        int rowCount = 128
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rowCount);
        _rowCount = rowCount;
    }

    internal int ReadCalls { get; private set; }

    internal int LiveCursors { get; private set; }

    public bool IsUnbounded => false;

    public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
        GraphTickRange demand,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);
        LiveCursors++;

        return ValueTask.FromResult<IGraphJourneyAvailabilityCursor>(new Cursor(this, demand, execution));
    }

    private sealed class Cursor : IGraphJourneyAvailabilityCursor
    {
        private readonly GraphTickRange _demand;
        private readonly GraphExecutionScope _execution;
        private readonly JourneyRejectedTargetSource _owner;

        private bool _disposed;
        private int _position;

        public Cursor(
            JourneyRejectedTargetSource owner,
            GraphTickRange demand,
            GraphExecutionScope execution
        )
        {
            _owner = owner;
            _demand = demand;
            _execution = execution;
            Coverage = new GraphJourneyTemporalCoverage(demand, demand.StartInclusive, false);
        }

        public GraphJourneyTemporalCoverage Coverage { get; private set; }

        public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
            int maximumWindows,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _execution.Checkpoint(cancellationToken);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWindows);
            _owner.ReadCalls++;
            var count = Math.Min(maximumWindows, _owner._rowCount - _position);

            if (count == 0)
            {
                Coverage = new GraphJourneyTemporalCoverage(_demand, _demand.EndExclusive, true);

                return ValueTask.FromResult<GraphJourneyWindowBatch?>(null);
            }

            var batch = new GraphJourneyWindowBatch(_execution, count);

            try
            {
                for (var index = 0; index < count; index++)
                {
                    batch.Append(0, 1);
                    _position++;
                }

                var complete = _position == _owner._rowCount;
                Coverage = new GraphJourneyTemporalCoverage(
                    _demand,
                    complete
                        ? _demand.EndExclusive
                        : _demand.StartInclusive,
                    complete);

                return ValueTask.FromResult<GraphJourneyWindowBatch?>(batch);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(GraphReadCleanup.Capture(batch, primary));

                throw;
            }
        }

        public ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                _disposed = true;
                _owner.LiveCursors--;
            }

            return ValueTask.CompletedTask;
        }
    }
}
