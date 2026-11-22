namespace Doka.Graph.Tests;

public sealed class GraphRecurrenceOccurrenceTests
{
    [Fact]
    public void HasNextFor_OriginalUtcIndices_AreNotReconstructedFromAConnectedUnion()
    {
        // Arrange
        var rule = GraphDurationContributionTests.Rule(0, 3, 1, 3);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var selector = new UtcPeriodOccurrenceCursor(rule, new GraphPeriodicIndexRange(0, 2), execution);
        var rows = new List<GraphRecurrenceOccurrence>();

        // Act
        while (selector.HasNextFor(TestContext.Current.CancellationToken))
        {
            execution.Retain(1);
            rows.Add(selector.ReadNextFor(TestContext.Current.CancellationToken));
            execution.Release(1);
        }

        selector.Dispose();
        using var availability = new UtcPeriodCursor(rule, new GraphTickRange(0, 5));
        var union = availability.ReadNext();

        // Assert
        Assert.Collection(
            rows,
            row =>
            {
                Assert.Equal(0, row.Position);
                Assert.Equal(1, row.ValidOccurrenceNumber);
                Assert.Equal(0, row.OriginalStart);
                Assert.Equal(3, row.OriginalEnd);
            },
            row =>
            {
                Assert.Equal(1, row.Position);
                Assert.Equal(2, row.ValidOccurrenceNumber);
                Assert.Equal(1, row.OriginalStart);
                Assert.Equal(4, row.OriginalEnd);
            },
            row =>
            {
                Assert.Equal(2, row.Position);
                Assert.Equal(3, row.ValidOccurrenceNumber);
                Assert.Equal(2, row.OriginalStart);
                Assert.Equal(5, row.OriginalEnd);
            });

        Assert.Equal((Int128)0, union.Start);
        Assert.Equal((Int128)5, union.End);
        Assert.False(availability.HasNext);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false, 2, null)]
    [InlineData(true, 4, 3L)]
    public void HasOccurrenceFor_CalendarPositions_DoNotInventGlobalCountAfterAnUncountedSeek(
        bool counted,
        long position,
        long? countReceipt
    )
    {
        // Arrange
        var anchor = CalendarTestFixtures.Utc(2026, 1, 1);
        var day = CalendarTestFixtures.Utc(
            2026,
            counted
                ? 5
                : 3,
            31);

        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            anchor,
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            new GraphCalendarPattern.Monthly(1, 31, GraphMissingDay.Skip),
            bounds: new GraphRecurrenceBounds(
                counted
                    ? 3
                    : null,
                null,
                null));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var selector = new CalendarOccurrenceCursor(rule, CalendarTestFixtures.Range(day, day.AddDays(1)), execution);

        // Act
        var hasNext = selector.HasOccurrenceFor(TestContext.Current.CancellationToken);
        execution.Retain(1);
        var row = selector.ReadOccurrenceFor(TestContext.Current.CancellationToken);
        execution.Release(1);
        selector.Dispose();

        // Assert
        Assert.True(hasNext);
        Assert.Equal(position, row.Position);
        Assert.Equal(
            countReceipt is { } receipt
                ? receipt
                : null,
            row.ValidOccurrenceNumber);

        Assert.Equal(
            (Int128)day.AddHours(9)
                .Ticks,
            row.OriginalStart);

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void Add_OmittedFirstPartner_DoesNotRenumberTheSecondSelection()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var selected = new CalendarResolvedOccurrence(execution);

        // Act
        selected.Add(10, 10, GraphGeneratedWindowPolicy.SkipOccurrence);
        selected.Add(20, 30, GraphGeneratedWindowPolicy.SkipOccurrence);
        var count = selected.Count;
        var partner = selected.PartnerAt(0);
        GraphReadCleanup.Throw(selected.Release());

        // Assert
        Assert.Equal(1, count);
        Assert.Equal(1, partner);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task DrainAsync_BothFoldPartners_ShareCountButKeepIndependentOriginalDurationOrigins()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 10, 25);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            day,
            new GraphCalendarWindow.StartWithDuration(new TimeSpan(2, 15, 0), TimeSpan.FromMinutes(10)),
            fold: GraphClockFold.Both,
            bounds: new GraphRecurrenceBounds(1, null, null));

        var template = GraphDurationContributionTests.Template(
            new GraphDurationSection.Affine(
                new GraphTimeWindow(
                    GraphDurationContributionTests.Utc(0),
                    GraphDurationContributionTests.Utc(TimeSpan.TicksPerHour)),
                TimeSpan.FromTicks(1),
                GraphDurationContributionTests.Utc(0),
                1,
                TimeSpan.TicksPerMinute));

        var source = new GraphRecurringDurationSource(template, rule);

        // Act
        var result = await DurationContributionFixture.DrainAsync(
            source,
            CalendarTestFixtures.Range(day, day.AddDays(1)),
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Collection(
            result.Rows,
            row =>
            {
                Assert.Equal(
                    new BigInteger(
                        day.AddMinutes(15)
                            .Ticks),
                    row.OriginShift);

                Assert.Equal(
                    new BigInteger(
                        day.AddMinutes(15)
                            .Ticks),
                    row.Domain.StartInclusive);
            },
            row =>
            {
                Assert.Equal(
                    new BigInteger(
                        day.AddMinutes(75)
                            .Ticks),
                    row.OriginShift);

                Assert.Equal(
                    new BigInteger(
                        day.AddMinutes(75)
                            .Ticks),
                    row.Domain.StartInclusive);
            });

        Assert.Equal(0, result.Retained);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WindowsAsync_TrueAvailability_RetainsFiniteKSeparatelyFromInfinity(
        bool infinite
    )
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var rule = infinite
            ? GraphDurationContributionTests.Rule(null, null, 1, 1)
            : GraphDurationContributionTests.Rule(maximum - 1, maximum, 1, 2);

        var source = new GraphRecurrenceAvailabilitySource(rule);

        // Act
        var rows = await DurationContributionFixture.WindowsAsync(
            source,
            new GraphTickRange(maximum, maximum + 1),
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            infinite
                ? null
                : new BigInteger(maximum + 1),
            Assert.Single(rows)
                .EndExclusive);

        Assert.Equal(infinite, source.IsUnbounded);
    }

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
