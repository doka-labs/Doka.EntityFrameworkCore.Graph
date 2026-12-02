namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyObservationTests
{
    /// <summary>
    /// DJO-08: observed exact and exploratory calls preserve independent source and cleanup failures.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExploreAsync_SourceAndCleanupObjects_RemainErrorsWithObservations(
        bool exploratory
    )
    {
        // Arrange
        var read = new InvalidOperationException("literal source read failure");
        var cleanup = new IOException("independent source cleanup failure");
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))])
        {
            JourneyReadFailure = read,
            JourneyDisposeFailure = cleanup,
        };

        var diagnostics = Observed();
        var traversal = Traversal(source, diagnostics);

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            if (exploratory)
            {
                await traversal.ExploreAsync(
                    "S",
                    "T",
                    Exact(),
                    options: Measured(),
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
            else
            {
                await traversal.ExecuteAsync(
                    "S",
                    "T",
                    Exact(),
                    options: Measured(),
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken);
            }
        });

        // Assert
        var final = AssertClosed(source, diagnostics);
        var failures = Assert
            .IsType<AggregateException>(error)
            .Flatten()
            .InnerExceptions;

        Assert.Collection(failures, failure => Assert.Same(read, failure), failure => Assert.Same(cleanup, failure));
        Assert.Equal(1, final.Work(GraphObservationMetric.EdgeSourceOpens));
        Assert.Equal(1, final.Work(GraphObservationMetric.EdgeSourceReads));
        Assert.Equal(0, final.Work(GraphObservationMetric.EdgeSourceEofs));
        Assert.Equal(1, final.Work(GraphObservationMetric.CursorCleanups));
        Assert.Equal(1, source.JourneyDisposeCalls);
    }

    /// <summary>DJO-09: an actual current examination limit gives an incomplete proof with no partial output.</summary>
    [Fact]
    public async Task ExploreAsync_Current_WorkBudgetStopIsTruthfullyIncomplete()
    {
        // Arrange
        var source = TwoHop();
        var diagnostics = Observed();

        // Act
        var result = await Traversal(source, diagnostics)
            .ExploreAsync(
                "S",
                "T",
                Exact(),
                options: Measured(0),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var final = AssertClosed(source, diagnostics);
        Assert.False(result.IsComplete);
        Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
        Assert.Null(result.Result);
        Assert.Null(result.Incumbent);
        Assert.Equal(0, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(
            0,
            final.Role(GraphRetainedRole.TimedOutputStep)
                .Acquired);

        Assert.Equal(0, final.Work(GraphObservationMetric.OutputStepsConstructed));
    }

    /// <summary>DJO-10: a current-owned acquisition failure during real cursor cleanup remains an error.</summary>
    [Fact]
    public async Task ExploreAsync_OwnedCleanupBudget_CannotBecomeExploratorySuccess()
    {
        // Arrange
        var clock = new ControlledClock();
        var target = new CleanupBudgetAvailability(clock);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", target)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

        var diagnostics = Observed();
        var options = new GraphQueryOptions
        {
            MaxRetainedSearchStates = 256,
            MaxElapsedTime = TimeSpan.FromTicks(10),
        };

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await Traversal(source, diagnostics, clock)
                .ExploreAsync(
                    "S",
                    "T",
                    Exact(),
                    options: options,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        AssertClosed(source, diagnostics);
        Assert.Equal(0, target.LiveCursors);
        var budget = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Same(target.Failure, budget);
        Assert.Equal(GraphBudgetKind.ElapsedTime, budget.Budget);
        Assert.True(source.LastExecution!.IsOwnedBudgetFailure(budget));
        Assert.True(budget.HasCleanupOrigin);
        Assert.False(source.LastExecution.IsEligibleBudgetStop(budget));
        Assert.Equal(1, target.DisposeCalls);
    }

    /// <summary>DJO-16: an actual elapsed stop transfers only its already completed independent incumbent.</summary>
    [Fact]
    public async Task ExploreAsync_CompleteIncumbent_TransfersAfterOptionalStop()
    {
        // Arrange
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.Zero)]);

        var diagnostics = Observed();
        long previous = 0;
        var expired = false;
        var clock = new ControlledClock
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

                // WHY: This is the proven publication/output-before-first-retirement schedule;
                // no owner count or elapsed stop is manufactured by the observation collector.
                expired = retained < previous;
                previous = retained;

                return expired
                    ? 10
                    : 0;
            },
        };

        var options = new GraphQueryOptions
        {
            MaxRetainedSearchStates = 256,
            MaxElapsedTime = TimeSpan.FromTicks(10),
        };

        // Act
        var result = await Traversal(source, diagnostics, clock, GraphJourneyReduction.None)
            .ExploreAsync(
                "S",
                "T",
                Exact(),
                options: options,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var final = AssertClosed(source, diagnostics);
        Assert.True(expired);
        Assert.False(result.IsComplete);
        Assert.Equal(GraphStopReason.ElapsedTimeLimit, result.StopReason);
        Assert.Null(result.Result);
        Assert.NotNull(result.Incumbent);
        Assert.Equal(
            11,
            Assert.Single(result.Incumbent)
                .Edge.Key);

        Assert.Equal(0, result.Incumbent.Duration.Ticks);
        Assert.Equal(
            1,
            final.Role(GraphRetainedRole.TimedOutputStep)
                .Acquired);

        Assert.Equal(1, final.Work(GraphObservationMetric.OutputStepsConstructed));
        Assert.Equal(0, final.Work(GraphObservationMetric.OutputStepsCleared));
    }

    /// <summary>DJO-18: a real earlier scope's budget failure cannot become the current exploration stop.</summary>
    [Fact]
    public async Task ExploreAsync_ForeignRealBudgetFailure_IsStillASourceError()
    {
        // Arrange
        var earlier = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 0 },
            TestContext.Current.CancellationToken);

        var marker = DeniedForeignAcquisition(earlier);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]) { JourneyReadFailure = marker };

        var diagnostics = Observed();

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source, diagnostics)
            .ExploreAsync(
                "S",
                "T",
                Exact(),
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        AssertClosed(source, diagnostics);
        Assert.Equal(0, earlier.RetainedRecords);
        Assert.Same(marker, error);
        Assert.True(earlier.IsOwnedBudgetFailure(marker));
        Assert.False(source.LastExecution!.IsOwnedBudgetFailure(marker));
        Assert.False(source.LastExecution.IsEligibleBudgetStop(marker));
        Assert.False(marker.HasCleanupOrigin);
    }
}
