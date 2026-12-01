namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyAcceptanceTests
{
    /// <summary>Separates existence, witnesses, optima, completed negatives and exploratory metadata.</summary>
    [Theory]
    [MemberData(nameof(TerminalModes))]
    public async Task ExploreAsync_EveryTerminalFamily_ReportsTheProofItActuallyCompleted(
        GraphJourneyObjective objective,
        bool connected,
        bool exploratory
    )
    {
        // Arrange
        var graph = CreateGraph(
            ["A", "B"],
            connected
                ? [Edge(11, "A", "B", 1, end: 2)]
                : []);

        var request = CreateRequest(objective: objective, wait: GraphJourneyWaitMode.Forbidden);
        var source = GraphJourneyOracle.CreateSource(graph);
        var traversal = Engine(source);
        GraphJourneyResult<string, string, int>? result;
        GraphJourneyExploration<string, string, int>? exploration = null;

        // Act
        if (exploratory)
        {
            exploration = await traversal.ExploreAsync(
                "A",
                "B",
                request,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);

            result = exploration.Result;
        }
        else
        {
            result = await traversal.ExecuteAsync(
                "A",
                "B",
                request,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken);
        }

        // Assert
        Assert.NotNull(result);
        Assert.Equal(objective, result.Objective);
        Assert.Equal(connected, result.Exists);
        Assert.Equal(
            connected && objective is GraphJourneyObjective.EarliestArrival or GraphJourneyObjective.Fastest,
            result.IsOptimal);

        if (connected && objective is not GraphJourneyObjective.Existence)
        {
            var journey = Assert.IsType<GraphJourney<string, string, int>>(result.Journey);
            GraphJourneyWitnessOracle.AssertValid(graph, "A", "B", request, journey);
            Assert.Single(journey);
            Assert.Equal(1, journey.ArrivalUtc.Ticks);
        }
        else
        {
            Assert.Null(result.Journey);
        }

        if (exploration is not null)
        {
            Assert.True(exploration.IsComplete);
            Assert.Equal(GraphStopReason.Completed, exploration.StopReason);
            Assert.Same(result.Journey, exploration.Incumbent);
        }

        AssertReleased(source);
    }

    /// <summary>Preserves optional acquisition stops without fabricating completed negatives or witnesses.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ExploreAsync_ARealZeroBudget_IsAnErrorForExactAndAnUnknownForExploration(
        bool retained,
        bool exploratory
    )
    {
        // Arrange
        var graph = CreateGraph(["A", "B"], Edge(11, "A", "B", 1, end: 2));
        var source = GraphJourneyOracle.CreateSource(graph);
        var traversal = Engine(source);
        var request = CreateRequest(wait: GraphJourneyWaitMode.Forbidden);
        var options = retained
            ? new GraphQueryOptions { MaxRetainedSearchStates = 0 }
            : new GraphQueryOptions { MaxExaminedTransitions = 0 };

        GraphJourneyExploration<string, string, int>? exploration = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (exploratory)
            {
                exploration = await traversal.ExploreAsync(
                    "A",
                    "B",
                    request,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
            else
            {
                await traversal.ExecuteAsync(
                    "A",
                    "B",
                    request,
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
        });

        // Assert
        if (exploratory)
        {
            Assert.Null(error);
            Assert.NotNull(exploration);
            Assert.False(exploration.IsComplete);
            Assert.Null(exploration.Result);
            Assert.Null(exploration.Incumbent);
            Assert.Equal(
                retained
                    ? GraphStopReason.RetainedStateLimit
                    : GraphStopReason.TransitionLimit,
                exploration.StopReason);
        }
        else
        {
            Assert.Equal(
                retained
                    ? GraphBudgetKind.RetainedSearchStates
                    : GraphBudgetKind.ExaminedTransitions,
                Assert.IsType<GraphBudgetExceededException>(error)
                    .Budget);
        }

        AssertReleased(source);
    }

    /// <summary>Checks GA-054N, GA-066N, GA-067N and GX-DURATION-MISSING at a real required departure.</summary>
    [Theory]
    [InlineData("GA-054N", "conflict", false)]
    [InlineData("GA-054N", "conflict", true)]
    [InlineData("GA-054N", "missing", false)]
    [InlineData("GA-054N", "missing", true)]
    [InlineData("GA-066N", "negative", false)]
    [InlineData("GA-066N", "negative", true)]
    [InlineData("GA-067N", "fraction", false)]
    [InlineData("GA-067N", "fraction", true)]
    [InlineData("GX-DURATION-MISSING", "missing", false)]
    [InlineData("GX-DURATION-MISSING", "missing", true)]
    public async Task ExploreAsync_MissingAmbiguousAndNegativeDurations_RemainClassifiedErrors(
        string caseId,
        string variant,
        bool exploratory
    )
    {
        // Arrange
        var failureReason = variant switch
        {
            "conflict" => GraphDurationFailureReason.ConflictingSources,
            "missing" => GraphDurationFailureReason.MissingDuration,
            _ => GraphDurationFailureReason.NegativeDuration,
        };

        var raw = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(0, 20),
                new GraphDurationFunction(
                    variant == "fraction"
                        ? -1
                        : 1,
                    0,
                    variant == "fraction"
                        ? 2
                        : 1),
                0),
        ]);

        var hasPrefix = caseId == "GA-054N";
        var invalid = new JourneyTestEdge<string>(
            hasPrefix
                ? 12
                : 11,
            hasPrefix
                ? "B"
                : "A",
            hasPrefix
                ? "C"
                : "B",
            variant switch
            {
                "conflict" => TimeSpan.Zero,
                "negative" => TimeSpan.FromTicks(-1),
                _ => null,
            },
            variant is "conflict" or "fraction"
                ? raw
                : null,
            new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 20)]));

        var source = hasPrefix
            ? new GraphJourneyReadSourceFixture<string>(
                [Node("A"), Node("B"), Node("C")],
                [new JourneyTestEdge<string>(11, "A", "B", TimeSpan.FromTicks(10)), invalid])
            : new GraphJourneyReadSourceFixture<string>([Node("A"), Node("B")], [invalid]);

        var target = hasPrefix
            ? "C"
            : "B";

        var request = CreateRequest(wait: GraphJourneyWaitMode.Forbidden);
        var traversal = Engine(source);

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (exploratory)
            {
                await traversal.ExploreAsync(
                    "A",
                    target,
                    request,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
            else
            {
                await traversal.ExecuteAsync(
                    "A",
                    target,
                    request,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
        });

        // Assert
        var duration = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(failureReason, duration.DurationReason);
        Assert.Equal(GraphErrorCode.InvalidData, duration.Code);
        Assert.Equal(0, raw.LiveCursors);
        AssertReleased(source);
    }

    /// <summary>Retains the original read and independent cleanup errors for exact and exploratory terminals.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExploreAsync_SourceAndCleanupFailures_RemainErrorsWithTheirOriginalObjects(
        bool exploratory
    )
    {
        // Arrange
        var primary = new InvalidOperationException("literal source failure");
        var cleanup = new IOException("literal cleanup failure");
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("A"), Node("B")],
            [new JourneyTestEdge<string>(11, "A", "B", TimeSpan.FromTicks(1))])
        {
            JourneyReadFailure = primary,
            JourneyDisposeFailure = cleanup,
        };

        var traversal = Engine(source);
        var request = CreateRequest();

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (exploratory)
            {
                await traversal.ExploreAsync(
                    "A",
                    "B",
                    request,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
            else
            {
                await traversal.ExecuteAsync(
                    "A",
                    "B",
                    request,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
        });

        // Assert
        var aggregate = Assert.IsType<AggregateException>(error);
        Assert.Collection(
            aggregate.InnerExceptions,
            first => Assert.Same(primary, first),
            second => Assert.Same(cleanup, second));

        AssertReleased(source);
    }

    /// <summary>Preserves cancellation as an error rather than turning it into a successful exploration stop.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExploreAsync_PrecanceledTerminals_PreserveCancellationWithoutOpeningAReader(
        bool exploratory
    )
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("A"), Node("B")],
            [new JourneyTestEdge<string>(11, "A", "B", TimeSpan.FromTicks(1))]);

        var traversal = Engine(source);
        var request = CreateRequest();

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (exploratory)
            {
                await traversal.ExploreAsync(
                    "A",
                    "B",
                    request,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: cancellation.Token);
            }
            else
            {
                await traversal.ExecuteAsync(
                    "A",
                    "B",
                    request,
                    direction: GraphTraversalDirection.Forward,
                    options: null,
                    cancellationToken: cancellation.Token);
            }
        });

        // Assert
        Assert.Equal(
            cancellation.Token,
            Assert.IsType<OperationCanceledException>(error)
                .CancellationToken);

        Assert.Equal(0, source.JourneyOpenCalls);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.False(source.ReaderOpen);
    }
}
