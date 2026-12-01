namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyContinuationTests
{
    /// <summary>Stops a real infinite recurrence once the earliest incoming prefix is certified.</summary>
    [Fact]
    public async Task EarliestTargetArrivalAsync_Target_FloorUsesEarliestPrefixWithoutDrainingInfinitePeriodicFuture()
    {
        // Arrange
        var periodic = GraphRecurrencePreparation.Prepare(
            new GraphRecurrence.UtcPeriodic(
                new GraphTimeWindow(Utc(20 * Second), Utc(21 * Second)),
                TimeSpan.FromSeconds(10),
                new GraphRecurrenceBounds(null, null, null)),
            GraphTimePolicy.Ticks);

        var availability = new FirstReadOnlyAvailability(new GraphRecurrenceAvailabilitySource(periodic));
        var source = Source([new JourneyTestEdge<string>(1, "S", "T", TimeSpan.Zero, Availability: availability)]);
        var execution = new GraphExecutionScope(s_bounded, TestContext.Current.CancellationToken);

        // Act
        var floor = await GraphJourneyContinuation.EarliestTargetArrivalAsync(
            source,
            "T",
            0,
            DateTime.MaxValue.Ticks,
            GraphTraversalDirection.Forward,
            execution,
            null,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(20 * Second, floor);
        Assert.Equal(1, availability.ReadCalls);
        Assert.True(availability.IncompleteObserved);
        Assert.Equal(GraphTickRange.MaximumExclusive, availability.LastDemand!.Value.EndExclusive);
        Assert.Equal(0, availability.LiveCursors);
        Closed(source);
    }

    /// <summary>Uses readiness when a prefix has not yet certified its returned positive window.</summary>
    [Fact]
    public async Task EarliestTargetArrivalAsync_Target_FloorUnknownPrefixFallsBackWithoutFalseAbsence()
    {
        // Arrange
        var availability = new UnprovedPrefixAvailability();
        var source = Source([new JourneyTestEdge<string>(1, "S", "T", TimeSpan.Zero, Availability: availability)]);
        var execution = new GraphExecutionScope(s_bounded, TestContext.Current.CancellationToken);

        // Act
        var floor = await GraphJourneyContinuation.EarliestTargetArrivalAsync(
            source,
            "T",
            0,
            DateTime.MaxValue.Ticks,
            GraphTraversalDirection.Forward,
            execution,
            null,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, floor);
        Assert.Equal(1, availability.ReadCalls);
        Assert.Equal(0, availability.LiveCursors);
        Closed(source);
    }

    /// <summary>Closed target availability distinguishes a negative proof from a supported positive bound.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EarliestTargetArrivalAsync_Target_FloorCompleteCoveragePreservesPositiveAndNegativeCertificates(
        bool available
    )
    {
        // Arrange
        var source = Source(
        [
            new JourneyTestEdge<string>(
                1,
                "S",
                "T",
                TimeSpan.Zero,
                Availability: available
                    ? Windows(20, 21)
                    : Windows(0, 1)),
        ]);

        var execution = new GraphExecutionScope(s_bounded, TestContext.Current.CancellationToken);

        // Act
        var floor = await GraphJourneyContinuation.EarliestTargetArrivalAsync(
            source,
            "T",
            10,
            DateTime.MaxValue.Ticks,
            GraphTraversalDirection.Forward,
            execution,
            null,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            available
                ? 20
                : DateTime.MaxValue.Ticks + 1,
            floor);

        Closed(source);
    }
}
