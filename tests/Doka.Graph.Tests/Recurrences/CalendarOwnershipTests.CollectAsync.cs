namespace Doka.Graph.Tests;

public sealed partial class CalendarOwnershipTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(16)]
    public async Task CollectAsync_EveryRetainedCapacityEither_CompletesOrFailsWithoutLeakingOwners(
        long capacity
    )
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 1, 1);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            bounds: new GraphRecurrenceBounds(3, null, null));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = capacity },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var cursor = rule.Open(CalendarTestFixtures.Range(day, day.AddDays(4)), execution);
        GraphTickRange[]? result = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            result = await GraphRecurrenceTestFixtures.CollectAsync(
                cursor,
                1,
                cancellationToken: TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();

        // Assert
        if (failure is null)
        {
            Assert.Equal(
                3,
                Assert.IsType<GraphTickRange[]>(result)
                    .Length);

            Assert.True(cursor.Coverage.IsComplete);
        }
        else
        {
            Assert.Equal(
                GraphBudgetKind.RetainedSearchStates,
                Assert.IsType<GraphBudgetExceededException>(failure)
                    .Budget);

            Assert.False(cursor.Coverage.IsComplete);
        }

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData("GW012", true)]
    [InlineData("RC015", false)]
    [InlineData("RB018", false)]
    public async Task CollectAsync_NeededPrefixProof_CannotBecomeSuccessfulEmptyCoverageAtTimeBudgetEnd(
        string caseId,
        bool omitAll
    )
    {
        // Arrange
        var clock = new CountingClock();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(100),
                MaxRetainedSearchStates = 64,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            CalendarTestFixtures.Utc(1, 1, 1),
            omitAll
                ? CalendarTestFixtures.Boundaries(10, 0, 9, 0)
                : CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            generated: GraphGeneratedWindowPolicy.SkipOccurrence,
            bounds: new GraphRecurrenceBounds(long.MaxValue, null, null));

        var request = CalendarTestFixtures.Range(
            CalendarTestFixtures.Utc(9999, 1, 1),
            CalendarTestFixtures.Utc(9999, 1, 2));

        var cursor = rule.Open(request, execution);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphRecurrenceTestFixtures.CollectAsync(
                cursor,
                1,
                cancellationToken: TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();

        // Assert
        Assert.NotEmpty(caseId);
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(request.StartInclusive, cursor.Coverage.ProvenUntilExclusive);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task CollectAsync_CalendarIterations_DoNotConsumeGraphTransitionWorkOrConsultAnAbsentClockBudget()
    {
        // Arrange
        var clock = new GraphRecurrenceTestFixtures.ManualClock();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 64,
                MaxExaminedTransitions = 0,
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var day = CalendarTestFixtures.Utc(2026, 1, 1);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            bounds: new GraphRecurrenceBounds(3, null, null));

        var cursor = rule.Open(CalendarTestFixtures.Range(day, day.AddDays(4)), execution);

        // Act
        var result = await GraphRecurrenceTestFixtures.CollectAsync(
            cursor,
            1,
            cancellationToken: TestContext.Current.CancellationToken);

        await cursor.DisposeAsync();

        // Assert
        Assert.Equal(3, result.Length);
        Assert.Equal(0, clock.Reads);
        Assert.Equal(0, execution.ExaminedTransitions);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task CollectAsync_OnePreparedSnapshot_SupportsConcurrentIndependentOperationOwners()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 10, 25);
        var zone = CalendarTestFixtures.ClockZone();
        var rule = CalendarTestFixtures.Prepare(
            zone,
            day,
            CalendarTestFixtures.Boundaries(2, 15, 2, 45, pairing: GraphBoundaryPairing.Corresponding),
            fold: GraphClockFold.Both,
            bounds: new GraphRecurrenceBounds(1, null, null));

        var request = CalendarTestFixtures.Range(day, day.AddDays(1));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstCuts = new ProbeRecurrenceExceptions(GraphWindowSet.Empty) { OpenGate = gate };
        var secondCuts = new ProbeRecurrenceExceptions(GraphWindowSet.Empty) { OpenGate = gate };
        var firstExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var secondExecution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var firstCursor = rule.Open(request, firstExecution, firstCuts);
        var secondCursor = rule.Open(request, secondExecution, secondCuts);

        // Act
        var firstPending = GraphRecurrenceTestFixtures.CollectAsync(
            firstCursor,
            1,
            cancellationToken: TestContext.Current.CancellationToken);

        var secondPending = GraphRecurrenceTestFixtures.CollectAsync(
            secondCursor,
            1,
            cancellationToken: TestContext.Current.CancellationToken);

        var overlapped = !firstPending.IsCompleted
            && !secondPending.IsCompleted
            && firstCuts.OpenCalls == 1
            && secondCuts.OpenCalls == 1;

        gate.SetResult();
        var results = await Task.WhenAll(firstPending, secondPending);
        await firstCursor.DisposeAsync();
        await secondCursor.DisposeAsync();

        // Assert
        Assert.True(overlapped);
        Assert.Same(zone, rule.Zone);
        Assert.Equal(results[0], results[1]);
        Assert.Equal(2, results[0].Length);
        Assert.Equal(0, firstExecution.RetainedRecords);
        Assert.Equal(0, secondExecution.RetainedRecords);
    }
}
