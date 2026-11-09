namespace Doka.Graph.Tests;

public sealed class GraphRecurrenceOccurrenceOwnershipTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(64)]
    public void PendingCalendarPartnersEitherTransferOrReleaseAfterDeniedReservation(
        long capacity
    )
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 10, 25);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            day,
            new GraphCalendarWindow.StartWithDuration(new TimeSpan(2, 15, 0), TimeSpan.FromMinutes(10)),
            fold: GraphClockFold.Both,
            bounds: new GraphRecurrenceBounds(1, null, null));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = capacity },
            timeProvider: default,
            observations: default,
            cancellationToken: TestContext.Current.CancellationToken);

        var selector = new CalendarOccurrenceCursor(rule, CalendarTestFixtures.Range(day, day.AddDays(1)), execution);
        var count = 0;

        // Act
        var error = Record.Exception(() =>
        {
            // WHY: Record.Exception completes this callback before selector is disposed.
            // ReSharper disable once AccessToDisposedClosure
            while (selector.HasOccurrenceFor(TestContext.Current.CancellationToken))
            {
                execution.Retain(1);

                // WHY: Record.Exception completes this callback before selector is disposed.
                // ReSharper disable once AccessToDisposedClosure
                selector.ReadOccurrenceFor(TestContext.Current.CancellationToken);
                execution.Release(1);
                count++;
            }
        });

        selector.Dispose();

        // Assert
        if (error is null)
        {
            Assert.Equal(2, count);
        }
        else
        {
            Assert.Equal(
                GraphBudgetKind.RetainedSearchStates,
                Assert.IsType<GraphBudgetExceededException>(error)
                    .Budget);
        }

        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void DisposingAfterFirstFoldPartnerReleasesItsIndependentPendingPartner()
    {
        // Arrange
        var day = CalendarTestFixtures.Utc(2026, 10, 25);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.ClockZone(),
            day,
            new GraphCalendarWindow.StartWithDuration(new TimeSpan(2, 15, 0), TimeSpan.FromMinutes(10)),
            fold: GraphClockFold.Both,
            bounds: new GraphRecurrenceBounds(1, null, null));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            timeProvider: default,
            observations: default,
            cancellationToken: TestContext.Current.CancellationToken);

        var selector = new CalendarOccurrenceCursor(rule, CalendarTestFixtures.Range(day, day.AddDays(1)), execution);

        // Act
        var hasNext = selector.HasOccurrenceFor(TestContext.Current.CancellationToken);
        execution.Retain(1);
        var first = selector.ReadOccurrenceFor(TestContext.Current.CancellationToken);
        execution.Release(1);
        var pending = execution.RetainedRecords;
        selector.Dispose();
        selector.Dispose();

        // Assert
        Assert.True(hasNext);
        Assert.Equal(0, first.SelectedPartner);
        Assert.True(pending > 0);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void CountPrefixTimeBudgetDoesNotBecomeEmptyOriginalSelection()
    {
        // Arrange
        var clock = new ArmedContributionClock { Armed = true };
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
                MaxRetainedSearchStates = 128,
            },
            timeProvider: clock,
            observations: default,
            cancellationToken: TestContext.Current.CancellationToken);

        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            CalendarTestFixtures.Utc(1, 1, 1),
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            bounds: new GraphRecurrenceBounds(long.MaxValue, null, null));

        var day = CalendarTestFixtures.Utc(9999, 1, 1);
        var selector = new CalendarOccurrenceCursor(rule, CalendarTestFixtures.Range(day, day.AddDays(1)), execution);

        // Act
        // WHY: Record.Exception completes this callback before selector is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => selector.HasOccurrenceFor(TestContext.Current.CancellationToken));
        selector.Dispose();

        // Assert
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.False(selector.IsSourceExhausted);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void CancellationUsesTheOriginalOperationTokenInsideSelection()
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellation.Token);

        var day = CalendarTestFixtures.Utc(2026, 1, 1);
        var rule = CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            day,
            CalendarTestFixtures.Boundaries(9, 0, 10, 0));

        var selector = new CalendarOccurrenceCursor(rule, CalendarTestFixtures.Range(day, day.AddDays(1)), execution);

        // Act
        cancellation.Cancel();

        // WHY: Record.Exception completes this callback before selector is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => selector.HasOccurrenceFor(TestContext.Current.CancellationToken));
        selector.Dispose();

        // Assert
        Assert.Equal(
            cancellation.Token,
            Assert.IsAssignableFrom<OperationCanceledException>(error)
                .CancellationToken);

        Assert.Equal(0, execution.RetainedRecords);
    }
}
