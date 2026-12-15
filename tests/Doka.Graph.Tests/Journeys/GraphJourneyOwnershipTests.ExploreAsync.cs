namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyOwnershipTests
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task ExploreAsync_ASecondDeparture_NeedsAnotherAttemptAndExactEofDoesNotInventAThird(
        long work,
        bool complete
    )
    {
        // Arrange
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("V"), Node("T")],
            [
                new JourneyTestEdge<string>(
                    11,
                    "S",
                    "V",
                    TimeSpan.FromTicks(1),
                    Availability: new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 2)])),
            ]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.EarliestArrival);

        var diagnostics = new GraphJourneyDiagnostics();

        // Act
        var result =
            await new GraphJourneyTraversal<string, string, int>(
                source,
                reductions: GraphJourneyReduction.None,
                diagnostics: diagnostics).ExploreAsync(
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
        Assert.Equal(work, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(work, diagnostics.Generated);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Null(result.Incumbent);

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
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task ExploreAsync_TwoPendingTargetIntervals_CannotCloneTheFirstAnalyticalCredit(
        long work,
        bool complete
    )
    {
        // Arrange
        var availability =
            new JourneyLiteralAvailability([new GraphJourneyTemporalRange(1, 2), new GraphJourneyTemporalRange(3, 4)]);

        var source = new GraphJourneyReadSourceFixture<string>(
            [
                Node("S"),
                GraphJourneyReadSourceFixture<string>.Node("V", availability), Node("T"),
            ],
            [
                new JourneyTestEdge<string>(
                    11,
                    "S",
                    "V",
                    TimeSpan.Zero,
                    Availability: new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 4)])),
            ]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.EarliestArrival);

        var diagnostics = new GraphJourneyDiagnostics();

        // Act
        var result =
            await new GraphJourneyTraversal<string, string, int>(
                source,
                reductions: GraphJourneyReduction.None,
                diagnostics: diagnostics).ExploreAsync(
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
        Assert.Equal(work, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(work, diagnostics.Generated);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
    }

    [Fact]
    public async Task ExploreAsync_NativeReadAndCleanupFailures_KeepBothExactObjectsAndReleaseAllOwners()
    {
        // Arrange
        var read = new IOException("controlled journey read");
        var cleanup = new InvalidOperationException("controlled journey cleanup");
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.Zero)])
        {
            JourneyReadFailure = read,
            JourneyDisposeFailure = cleanup,
        };

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source)
            .ExploreAsync(
                "S",
                "T",
                Request(),
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var errors = Assert
            .IsType<AggregateException>(error)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(read, errors);
        Assert.Contains(cleanup, errors);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);
    }

    [Theory]
    [InlineData(GraphBudgetKind.ExaminedTransitions)]
    [InlineData(GraphBudgetKind.RetainedSearchStates)]
    [InlineData(GraphBudgetKind.ElapsedTime)]
    public async Task ExploreAsync_ARealEarlierExecutionBudgetFailure_RemainsTheSameSourceError(
        GraphBudgetKind kind
    )
    {
        // Arrange
        var clock = new ManualClock();
        var earlier = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 0,
                MaxRetainedSearchStates = 0,
                MaxElapsedTime = TimeSpan.FromTicks(1),
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var marker = Assert.IsType<GraphBudgetExceededException>(
            Record.Exception(() =>
            {
                if (kind is GraphBudgetKind.ExaminedTransitions)
                {
                    earlier.AcquireTransition();
                }
                else if (kind is GraphBudgetKind.RetainedSearchStates)
                {
                    earlier.Retain(1);
                }
                else
                {
                    clock.Ticks = 1;
                    earlier.Checkpoint(TestContext.Current.CancellationToken);
                }
            }));

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.Zero)]) { JourneyReadFailure = marker };

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source)
            .ExploreAsync(
                "S",
                "T",
                Request(),
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(marker, error);
        Assert.False(source.LastExecution!.IsOwnedBudgetFailure(marker));
        Assert.Equal(0, source.LastExecution.RetainedRecords);
    }

    [Fact]
    public async Task ExploreAsync_AnOwnedElapsed_StopAfterIncumbentPreparationTransfersOnlyThatCompleteWitness()
    {
        // Arrange
        var diagnostics = new GraphJourneyDiagnostics();
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.Zero)]);

        long previous = 0;
        var expired = false;
        var clock = new ManualClock
        {
            Observe = () =>
            {
                if (expired)
                {
                    return 10;
                }

                if (diagnostics.Admitted == 0
                    || source.LastExecution?.RetainedRecords is not { } retained)
                {
                    return 0;
                }

                // WHY: After admission, publication and output reservation only increase owned records.
                // The first retirement follows the fully prepared incumbent; no counter is manufactured.
                var retired = retained < previous;
                previous = retained;
                expired |= retired;

                return expired
                    ? 10
                    : 0;
            },
        };

        // Act
        var result =
            await new GraphJourneyTraversal<string, string, int>(
                source,
                timeProvider: clock,
                reductions: GraphJourneyReduction.None,
                diagnostics: diagnostics).ExploreAsync(
                "S",
                "T",
                Request(),
                options: new GraphQueryOptions
                {
                    MaxElapsedTime = TimeSpan.FromTicks(10),
                    MaxRetainedSearchStates = 128,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(result.IsComplete);
        Assert.Equal(GraphStopReason.ElapsedTimeLimit, result.StopReason);
        Assert.Null(result.Result);
        Assert.NotNull(result.Incumbent);
        var journeyStep = Assert.Single(result.Incumbent);
        Assert.Equal(11, journeyStep.Edge.Key);
        Assert.Equal(0, result.Incumbent.Duration.Ticks);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task ExploreAsync_CancellationInsideRawProjection_StillReleasesEveryActualOwner()
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.Zero)]) { BeforeJourneyRead = cancellation.Cancel };

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source)
            .ExploreAsync(
                "S",
                "T",
                Request(),
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: cancellation.Token));

        // Assert
        Assert.Equal(
            cancellation.Token,
            Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                .CancellationToken);

        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task
        ExploreAsync_AnInternallyClosedRealCutSource_CannotTurnItsOwnedCleanupFailureIntoAnExploratoryStop(
            bool asynchronous
        )
    {
        // Arrange
        var clock = new ManualClock();
        var cuts = new CleanupBudgetCuts(clock, asynchronous);
        var rule = GraphDurationContributionTests.Rule(0, 1, 2, 1);
        var duration = new GraphRecurringDurationSource(
            GraphDurationContributionTests.Template(
                new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(1)), TimeSpan.FromTicks(1))),
            rule,
            cuts);

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [
                new JourneyTestEdge<string>(
                    11,
                    "S",
                    "T",
                    DurationSource: duration,
                    Availability: new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 1)])),
            ]);

        // Act
        var error = await Record.ExceptionAsync(async ()
            => await new GraphJourneyTraversal<string, string, int>(source, timeProvider: clock).ExploreAsync(
                "S",
                "T",
                Request(),
                options: new GraphQueryOptions
                {
                    MaxElapsedTime = TimeSpan.FromTicks(10),
                    MaxRetainedSearchStates = 256,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var marker = Assert.IsType<GraphBudgetExceededException>(cuts.Failure);
        Assert.Same(marker, error);
        Assert.True(source.LastExecution!.IsOwnedBudgetFailure(marker));
        Assert.True(marker.HasCleanupOrigin);
        Assert.False(source.LastExecution.IsEligibleBudgetStop(marker));
        Assert.Equal(1, cuts.DisposeCalls);
        Assert.Equal(0, cuts.LiveCursors);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
    }
}
