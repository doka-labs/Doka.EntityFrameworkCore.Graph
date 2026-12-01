namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyRangeTests
{
    /// <summary>Lets a sufficient native proof close before unneeded target-tail source work uses its credit.</summary>
    [Theory]
    [InlineData(GraphJourneyObjective.Existence)]
    [InlineData(GraphJourneyObjective.Any)]
    [InlineData(GraphJourneyObjective.EarliestArrival)]
    [InlineData(GraphJourneyObjective.Fastest)]
    public async Task ExploreAsync_AValidNativeProof_PrecedesUncompetitiveTargetTailIoUnderOneTransition(
        GraphJourneyObjective objective
    )
    {
        // Arrange
        var target = new RecordingAvailability();
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

        var request = Request(0, GraphJourneyStartMode.AtOrAfter, objective);
        var traversal = Traversal(source);
        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 1,
            MaxRetainedSearchStates = 256,
        };

        GraphJourneyExploration<string, string, int>? actual = null;

        // Act
        var error = await Record.ExceptionAsync(async () => actual = await traversal.ExploreAsync(
            "S",
            "T",
            request,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        WriteSourceObservation(request, source, target, actual, error);
        AssertSchedulingOwnersReleased(source, target);
        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
        Assert.False(source.IsTimeTranslationInvariant);
        Assert.Null(request.LatestFirstDepartureUtc);
        Assert.Null(request.LatestArrivalUtc);
        Assert.Null(error);
        Assert.NotNull(actual);
        Assert.True(actual.IsComplete);
        Assert.Equal(GraphStopReason.Completed, actual.StopReason);
        Assert.NotNull(actual.Result);
        Assert.True(actual.Result.Exists);
        Assert.Equal(objective, actual.Result.Objective);
        Assert.Equal(0, target.DedicatedTailOpenCalls);

        if (objective is GraphJourneyObjective.Existence)
        {
            Assert.Null(actual.Result.Journey);
            Assert.Null(actual.Incumbent);
        }
        else
        {
            var journey = Assert.IsType<GraphJourney<string, string, int>>(actual.Result.Journey);
            var journeyStep = Assert.Single(journey);
            Assert.Equal("S", journey.Start.Key);
            Assert.Equal("T", journey.End.Key);
            Assert.Equal(11, journeyStep.Edge.Key);
            Assert.Equal(1, journey.Duration.Ticks);
            Assert.NotNull(journey.FirstDepartureUtc);
            Assert.True(
                journey.FirstDepartureUtc.GetValueOrDefault()
                    .Ticks
                >= 0);

            Assert.True(journey.ArrivalUtc.Ticks < GraphTickRange.MaximumExclusive);

            if (objective is GraphJourneyObjective.EarliestArrival)
            {
                Assert.Equal(1, journey.ArrivalUtc.Ticks);
            }

            Assert.Equal(
                objective is GraphJourneyObjective.EarliestArrival or GraphJourneyObjective.Fastest,
                actual.Result.IsOptimal);
        }
    }

    /// <summary>Shows unnecessary tail I/O independently of a tight examination budget.</summary>
    [Fact]
    public async Task ExploreAsync_AValidNativeEarliestProof_OpensOnlyItsOrdinaryTargetSource()
    {
        // Arrange
        var target = new RecordingAvailability();
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

        var request = Request(0, GraphJourneyStartMode.AtOrAfter, GraphJourneyObjective.EarliestArrival);
        var traversal = Traversal(source);
        var options = new GraphQueryOptions
        {
            MaxExaminedTransitions = 100_000,
            MaxRetainedSearchStates = 256,
        };

        GraphJourneyExploration<string, string, int>? actual = null;

        // Act
        var error = await Record.ExceptionAsync(async () => actual = await traversal.ExploreAsync(
            "S",
            "T",
            request,
            options: options,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        WriteSourceObservation(request, source, target, actual, error);
        AssertSchedulingOwnersReleased(source, target);
        Assert.False(source.IsTimeTranslationInvariant);
        Assert.Null(request.LatestFirstDepartureUtc);
        Assert.Null(request.LatestArrivalUtc);
        Assert.Null(error);
        Assert.NotNull(actual);
        Assert.True(actual.IsComplete);
        Assert.Equal(GraphStopReason.Completed, actual.StopReason);
        Assert.NotNull(actual.Result);
        Assert.True(actual.Result.Exists);
        Assert.True(actual.Result.IsOptimal);
        var journey = Assert.IsType<GraphJourney<string, string, int>>(actual.Result.Journey);
        Assert.Single(journey);
        Assert.Equal(1, journey.ArrivalUtc.Ticks);
        Assert.Equal(1, journey.Duration.Ticks);
        Assert.Equal(1, target.OrdinaryOpenCalls);
        Assert.Equal(0, target.DedicatedTailOpenCalls);
        Assert.Equal(1, target.OpenCalls);
    }

    [Theory]
    [InlineData((int)TailFault.PrematureEof)]
    [InlineData((int)TailFault.RequestedMismatch)]
    [InlineData((int)TailFault.SourceError)]
    [InlineData((int)TailFault.OwnedReadBudget)]
    [InlineData((int)TailFault.OwnedCleanupBudget)]
    [InlineData((int)TailFault.OwnedAsyncCleanupBudget)]
    [InlineData((int)TailFault.SourceAndCleanup)]
    public async Task ExploreAsync_TargetTailFailures_PreserveTheirActualOriginAndRetireEveryOwner(
        int faultValue
    )
    {
        // Arrange
        var fault = (TailFault)faultValue;
        var clock = new TailClock();
        var target = new FailingTail(fault, clock);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

        var request = Request(DateTime.MaxValue.Ticks, GraphJourneyStartMode.Exact, GraphJourneyObjective.Any);
        GraphJourneyExploration<string, string, int>? result = null;

        // Act
        var error = await Record.ExceptionAsync(async () => result = await
            new GraphJourneyTraversal<string, string, int>(source, timeProvider: clock).ExploreAsync(
                "S",
                "T",
                request,
                options: new GraphQueryOptions
                {
                    MaxElapsedTime = TimeSpan.FromTicks(1),
                    MaxRetainedSearchStates = 256,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.Equal(0, target.LiveCursors);
        Assert.Equal(1, target.DisposeCalls);

        if (fault is TailFault.OwnedReadBudget)
        {
            var marker = Assert.IsType<GraphBudgetExceededException>(target.BudgetFailure);
            Assert.Null(error);
            Assert.NotNull(result);
            Assert.False(result.IsComplete);
            Assert.Null(result.Result);
            Assert.Null(result.Incumbent);
            Assert.Equal(GraphStopReason.ElapsedTimeLimit, result.StopReason);
            Assert.True(source.LastExecution.IsEligibleBudgetStop(marker));
            Assert.False(marker.HasCleanupOrigin);
        }
        else if (fault is TailFault.OwnedCleanupBudget or TailFault.OwnedAsyncCleanupBudget)
        {
            var marker = Assert.IsType<GraphBudgetExceededException>(target.BudgetFailure);
            Assert.Same(marker, error);
            Assert.Null(result);
            Assert.True(source.LastExecution.IsOwnedBudgetFailure(marker));
            Assert.True(marker.HasCleanupOrigin);
            Assert.False(source.LastExecution.IsEligibleBudgetStop(marker));
        }
        else if (fault is TailFault.SourceAndCleanup)
        {
            var aggregate = Assert.IsType<AggregateException>(error);
            Assert.Collection(
                aggregate.InnerExceptions,
                first => Assert.Same(target.SourceFailure, first),
                second => Assert.Same(target.CleanupFailure, second));

            Assert.Null(result);
        }
        else if (fault is TailFault.SourceError)
        {
            Assert.Same(target.SourceFailure, error);
            Assert.Null(result);
        }
        else
        {
            Assert.IsType<InvalidOperationException>(error);
            Assert.Null(result);
        }
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task ExploreAsync_DisjointQualifiedTailDomains_CannotCloneTheirFirstAnalysisCredit(
        long work,
        bool complete
    )
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var k = (BigInteger)maximum + 1;
        var target = new QualifiedTail(
        [
            new GraphJourneyTemporalRange(maximum, k), new GraphJourneyTemporalRange(k + 5, k + 6),
        ]);

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(2))]);

        var request = Request(maximum, GraphJourneyStartMode.Exact, GraphJourneyObjective.Any);

        // Act
        var result = await Traversal(source)
            .ExploreAsync(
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
        Assert.Equal(complete, result.IsComplete);
        Assert.Null(result.Incumbent);
        Assert.Equal(work, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Equal(0, target.LiveCursors);

        if (complete)
        {
            Assert.Equal(GraphJourneyOutcome.NoRoute, result.Result?.Outcome);
        }
        else
        {
            Assert.Null(result.Result);
            Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ExploreAsync_QualifiedWideExclusionAndItsNativeConsequence_ShareOneActualDomainFrame(
        long work
    )
    {
        // Arrange
        var target =
            new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, GraphTickRange.MaximumExclusive)]);

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

        var request = Request(0, GraphJourneyStartMode.AtOrAfter, GraphJourneyObjective.EarliestArrival);

        // Act
        var result = await Traversal(source)
            .ExploreAsync(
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
        Assert.True(result.IsComplete);
        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Equal(1, target.OpenCalls);
        Assert.Equal(0, target.LiveCursors);
        Assert.NotNull(result.Result);
        Assert.NotNull(result.Result.Journey);
        Assert.Equal(1, result.Result.Journey.ArrivalUtc.Ticks);
        Assert.Single(result.Result.Journey);
    }
}
