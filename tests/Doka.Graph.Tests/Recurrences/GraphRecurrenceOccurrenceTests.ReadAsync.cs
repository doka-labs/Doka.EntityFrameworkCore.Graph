namespace Doka.Graph.Tests;

public sealed partial class GraphRecurrenceOccurrenceTests
{
    [Fact]
    public async Task ReadAsync_ProgressiveDurationPrefix_DoesNotReadOrRetainAFutureUtcRelation()
    {
        // Arrange
        var source = new GraphRecurringDurationSource(
            GraphDurationContributionTests.Template(
                new GraphDurationSection.Constant(
                    new GraphTimeWindow(
                        GraphDurationContributionTests.Utc(0),
                        GraphDurationContributionTests.Utc(1)),
                    TimeSpan.FromTicks(2))),
            GraphDurationContributionTests.Rule(0, 1, 100, 1_000_000));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        execution.Retain(1);
        var cursor = await source.OpenAsync(
            new GraphTickRange(0, GraphTickRange.MaximumExclusive),
            execution,
            TestContext.Current.CancellationToken);

        // Act
        var first = await cursor.ReadAsync(1, TestContext.Current.CancellationToken);
        var coverage = cursor.Coverage;
        var retained = execution.RetainedRecords;
        var firstDomain = first![0].Domain;
        var firstFunction = first[0].Function;
        var firstOrigin = first[0].OriginShift;
        first.Dispose();
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(1, coverage.ProvenUntilExclusive);
        Assert.False(coverage.IsComplete);
        Assert.False(coverage.IsSourceExhausted);
        Assert.Equal(new GraphJourneyTemporalRange(0, 1), firstDomain);
        Assert.Equal(new GraphDurationFunction(2, 0, 1), firstFunction);
        Assert.Equal(BigInteger.Zero, firstOrigin);
        Assert.Equal(4, retained);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_LargeFiniteCalendarCount_HasABoundedFirstPrefixAndNoFutureRelationBuffer()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 1, 1);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            new GraphCalendarWindow.StartWithDuration(TimeSpan.FromHours(9), TimeSpan.FromHours(1)),
            bounds: new GraphRecurrenceBounds(100_000, null, null));

        var template = GraphDurationContributionTests.Template(
            new GraphDurationSection.Constant(
                new GraphTimeWindow(
                    GraphDurationContributionTests.Utc(0),
                    GraphDurationContributionTests.Utc(TimeSpan.TicksPerHour)),
                TimeSpan.FromTicks(3)));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        execution.Retain(1);
        var cursor = await new GraphRecurringDurationSource(template, rule).OpenAsync(
            CalendarTestFixtures.Range(day, day.AddDays(100_000)),
            execution,
            TestContext.Current.CancellationToken);

        // Act
        var first = await cursor.ReadAsync(1, TestContext.Current.CancellationToken);
        var row = first![0];
        var coverage = cursor.Coverage;
        var retained = execution.RetainedRecords;
        first.Dispose();
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(
            new GraphJourneyTemporalRange(
                day.AddHours(9)
                    .Ticks,
                day.AddHours(10)
                    .Ticks),
            row.Domain);

        Assert.Equal(
            new BigInteger(
                day.AddHours(9)
                    .Ticks),
            row.OriginShift);

        Assert.Equal(new GraphDurationFunction(3, 0, 1), row.Function);
        Assert.Equal(
            day.AddHours(10)
                .Ticks,
            coverage.ProvenUntilExclusive);

        Assert.False(coverage.IsComplete);
        Assert.False(coverage.IsSourceExhausted);

        // Two administrations and one handed-off batch with one row survive; no future dates are buffered.
        Assert.Equal(4, retained);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_Future_ConflictCannotAdvanceThePreviouslyHandedOffSafePrefix()
    {
        // Arrange
        var template = GraphDurationContributionTests.Template(
            new GraphDurationSection.Constant(
                new GraphTimeWindow(
                    GraphDurationContributionTests.Utc(0),
                    GraphDurationContributionTests.Utc(2)),
                TimeSpan.FromTicks(1)),
            new GraphDurationSection.Constant(
                new GraphTimeWindow(
                    GraphDurationContributionTests.Utc(1),
                    GraphDurationContributionTests.Utc(3)),
                TimeSpan.FromTicks(2)));

        var source = new GraphRecurringDurationSource(template, GraphDurationContributionTests.Rule(0, 3, 10, 1));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 16 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        execution.Retain(1);
        var cursor = await source.OpenAsync(new GraphTickRange(0, 3), execution, TestContext.Current.CancellationToken);

        // Act
        var first = await cursor.ReadAsync(1, TestContext.Current.CancellationToken);
        var row = first![0];
        var before = cursor.Coverage;
        first.Dispose();
        var error = await Record.ExceptionAsync(async () =>
            await cursor.ReadAsync(1, TestContext.Current.CancellationToken));

        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(new GraphDurationFunction(1, 0, 1), row.Function);
        Assert.Equal(new GraphJourneyTemporalRange(0, 2), row.Domain);
        Assert.Equal(1, before.ProvenUntilExclusive);
        Assert.False(before.IsComplete);
        Assert.Equal(
            GraphDurationFailureReason.ConflictingSections,
            Assert.IsType<GraphDurationException>(error)
                .DurationReason);

        Assert.Equal(before, cursor.Coverage);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_OrdinaryAdapter_HandsOffCanonicalSectionPrefixWithoutReadingTheFuture()
    {
        // Arrange
        var profile = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(
                new GraphTimeWindow(
                    GraphDurationContributionTests.Utc(0),
                    GraphDurationContributionTests.Utc(1)),
                TimeSpan.FromTicks(2)),
            new GraphDurationSection.Constant(
                new GraphTimeWindow(
                    GraphDurationContributionTests.Utc(100),
                    GraphDurationContributionTests.Utc(101)),
                TimeSpan.FromTicks(3)),
        ]);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        execution.Retain(1);
        var cursor = await new GraphDurationProfileSource(profile).OpenAsync(
            new GraphTickRange(0, 200),
            execution,
            TestContext.Current.CancellationToken);

        // Act
        var first = await cursor.ReadAsync(1, TestContext.Current.CancellationToken);
        var coverage = cursor.Coverage;
        var row = first![0];
        first.Dispose();
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(new GraphJourneyTemporalRange(0, 1), row.Domain);
        Assert.Equal(new GraphDurationFunction(2, 0, 1), row.Function);
        Assert.Equal(BigInteger.Zero, row.OriginShift);
        Assert.Equal(1, coverage.ProvenUntilExclusive);
        Assert.False(coverage.IsComplete);
        Assert.False(coverage.IsSourceExhausted);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
