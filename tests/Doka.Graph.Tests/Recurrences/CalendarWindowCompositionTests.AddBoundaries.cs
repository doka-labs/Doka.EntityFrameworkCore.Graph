namespace Doka.Graph.Tests;

public sealed partial class CalendarWindowCompositionTests
{
    [Theory]
    [InlineData(GraphBoundaryPairing.Corresponding)]
    [InlineData(GraphBoundaryPairing.Outer)]
    public void AddBoundaries_Cp006NonHourFold_UsesItsActualThirtyMinuteDifference(
        GraphBoundaryPairing pairing
    )
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var midnight = CalendarTestFixtures.Utc(2026, 10, 25);
        var starts = CalendarClockCandidates.Create(
            scope,
            midnight.AddMinutes(35)
                .Ticks,
            midnight.AddMinutes(65)
                .Ticks);

        var ends = CalendarClockCandidates.Create(
            scope,
            midnight.AddMinutes(45)
                .Ticks,
            midnight.AddMinutes(75)
                .Ticks);

        var selected = new CalendarResolvedOccurrence(scope);

        // Act
        CalendarWindowComposer.AddBoundaries(
            ref selected,
            ref starts,
            ref ends,
            pairing,
            GraphGeneratedWindowPolicy.Error);

        var count = selected.Count;
        var firstStart = selected.StartAt(0);
        var firstEnd = selected.EndAt(0);
        var lastEnd = selected.EndAt(count - 1);
        GraphReadCleanup.Throw(selected.Release(ends.Release(starts.Release())));

        // Assert
        Assert.Equal(
            pairing is GraphBoundaryPairing.Outer
                ? 1
                : 2,
            count);

        Assert.Equal(
            midnight.AddMinutes(35)
                .Ticks,
            firstStart);

        Assert.Equal(
            midnight.AddMinutes(
                    pairing is GraphBoundaryPairing.Outer
                        ? 75
                        : 45)
                .Ticks,
            firstEnd);

        Assert.Equal(
            midnight.AddMinutes(75)
                .Ticks,
            lastEnd);

        Assert.Equal(0, scope.RetainedRecords);
    }

    [Fact]
    public void AddBoundaries_Cp012CorrespondingPairing_UsesUtcOrderRatherThanInputOrder()
    {
        // Arrange
        var scope = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var starts = CalendarClockCandidates.Create(scope, 75, 15);
        var ends = CalendarClockCandidates.Create(scope, 105, 45);
        var selected = new CalendarResolvedOccurrence(scope);

        // Act
        CalendarWindowComposer.AddBoundaries(
            ref selected,
            ref starts,
            ref ends,
            GraphBoundaryPairing.Corresponding,
            GraphGeneratedWindowPolicy.Error);

        var first = (selected.StartAt(0), selected.EndAt(0));
        var second = (selected.StartAt(1), selected.EndAt(1));
        GraphReadCleanup.Throw(selected.Release(ends.Release(starts.Release())));

        // Assert
        Assert.Equal((15, 45), first);
        Assert.Equal((75, 105), second);
        Assert.Equal(0, scope.RetainedRecords);
    }
}
