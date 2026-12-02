namespace Doka.Graph.Tests;

public sealed partial class UtcPeriodCursorTests
{
    [Theory]
    [MemberData(nameof(FiniteCases))]
    public async Task DrainAsync_FiniteRules_MatchIndependentExplicitOccurrenceTickSets(
        int start,
        int width,
        int period,
        int count,
        int lastStart,
        int hardEnd
    )
    {
        // Arrange
        var raw = GraphRecurrenceTestFixtures.Rule(
            start,
            start + width,
            period,
            count,
            lastStart < 0
                ? null
                : lastStart,
            hardEnd < 0
                ? null
                : hardEnd);

        var rule = GraphRecurrencePreparation.Prepare(raw);
        var expected = GraphRecurrenceTestFixtures.ExplicitOracle(start, width, period, count, lastStart, hardEnd);

        // Act
        var result = await GraphRecurrenceTestFixtures.DrainAsync(
            rule,
            new GraphTickRange(0, 12),
            cuts: null,
            batchSize: 2,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, GraphRecurrenceTestFixtures.Points(result.Ranges, 12));
        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(12, result.Coverage.ProvenUntilExclusive);
        Assert.Equal(0, result.Retained);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task DrainAsync_FormallyPositiveWindowBeforeMinValue_StillConsumesItsCountPrefix(
        long count,
        bool expected
    )
    {
        // Arrange
        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(null, 0, 1, count));

        // Act
        var result = await GraphRecurrenceTestFixtures.DrainAsync(
            rule,
            new GraphTickRange(0, 1),
            cuts: null,
            batchSize: 2,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, result.Ranges.Length != 0);
        Assert.Null(rule.FirstWindow.Start);
        Assert.Equal(GraphRecurrenceTestFixtures.Utc(0), rule.FirstWindow.End);
        Assert.Equal(0, result.Retained);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DrainAsync_GenuineUnboundedSourceSides_RetainTheirMeaning(
        bool unboundedStart,
        bool unboundedEnd
    )
    {
        // Arrange
        var rule = GraphRecurrencePreparation.Prepare(
            GraphRecurrenceTestFixtures.Rule(
                unboundedStart
                    ? null
                    : 2,
                unboundedEnd
                    ? null
                    : 4,
                2));

        var expectedStart = unboundedStart
            ? 0
            : 2;

        // Act
        var result = await GraphRecurrenceTestFixtures.DrainAsync(
            rule,
            new GraphTickRange(0, 12),
            cuts: null,
            batchSize: 2,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var range = Assert.Single(result.Ranges);
        Assert.Equal(expectedStart, range.StartInclusive);
        Assert.Equal(12, range.EndExclusive);
        Assert.Equal(unboundedStart, rule.FirstWindow.Start is null);
        Assert.Equal(unboundedEnd, rule.FirstWindow.End is null);
    }

    [Fact]
    public async Task DrainAsync_MaximumDateTimePoint_UsesFiniteExcludedSuccessorWithoutInventingInfinity()
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var rule = GraphRecurrencePreparation.Prepare(
            GraphRecurrenceTestFixtures.Rule(maximum - 1, maximum, 1, 2));

        var request = GraphTickRange.Point(DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc));

        // Act
        var result = await GraphRecurrenceTestFixtures.DrainAsync(
            rule,
            request,
            cuts: null,
            batchSize: 2,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var range = Assert.Single(result.Ranges);
        Assert.Equal(maximum, range.StartInclusive);
        Assert.Equal(maximum + 1, range.EndExclusive);
        Assert.Equal(GraphTickRange.MaximumExclusive, result.Coverage.ProvenUntilExclusive);
        Assert.NotNull(rule.FirstWindow.End);
        Assert.True(result.Coverage.IsComplete);
    }

    [Fact]
    public async Task DrainAsync_FiniteShiftPastDateTimeRange_IsComparedExactlyBeforeOperationalClipping()
    {
        // Arrange
        var rule = GraphRecurrencePreparation.Prepare(
            GraphRecurrenceTestFixtures.Rule(null, 1, long.MaxValue, long.MaxValue));

        // Act
        var result = await GraphRecurrenceTestFixtures.DrainAsync(
            rule,
            new GraphTickRange(0, GraphTickRange.MaximumExclusive),
            cuts: null,
            batchSize: 2,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new GraphTickRange(0, GraphTickRange.MaximumExclusive), Assert.Single(result.Ranges));
        Assert.Equal(GraphRecurrenceTestFixtures.Utc(1), rule.FirstWindow.End);
        Assert.True(result.Coverage.IsComplete);
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(8, false)]
    public async Task DrainAsync_DirectLateCoverage_KeepsTheAbsoluteCountPrefixInsteadOfRebasingIt(
        long point,
        bool expected
    )
    {
        // Arrange
        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 1, 4, 2));
        var request = new GraphTickRange(point, point + 1);

        // Act
        var result = await GraphRecurrenceTestFixtures.DrainAsync(
            rule,
            request,
            cuts: null,
            batchSize: 2,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        if (expected)
        {
            Assert.Equal(request, Assert.Single(result.Ranges));
        }
        else
        {
            Assert.Empty(result.Ranges);
        }

        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(point + 1, result.Coverage.ProvenUntilExclusive);
        Assert.Equal(0, result.Retained);
    }

    [Fact]
    public async Task DrainAsync_StoredMicrosecond_FloorDoesNotFloorTheLaterQueryInstant()
    {
        // Arrange
        var rule = GraphRecurrencePreparation.Prepare(
            GraphRecurrenceTestFixtures.Rule(11, 29, 20, 1),
            GraphTimePolicy.Microseconds);

        // Act
        var result = await GraphRecurrenceTestFixtures.DrainAsync(
            rule,
            GraphTickRange.Point(GraphRecurrenceTestFixtures.Utc(19)),
            cuts: null,
            batchSize: 2,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new GraphTickRange(19, 20), Assert.Single(result.Ranges));
        Assert.Equal(GraphRecurrenceTestFixtures.Utc(10), rule.FirstWindow.Start);
        Assert.Equal(GraphRecurrenceTestFixtures.Utc(20), rule.FirstWindow.End);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DrainAsync_StoredBounds_UseDeclaredPrecisionWithoutReducingFineQueryTicks(
        bool lastStartBound
    )
    {
        // Arrange
        var raw = lastStartBound
            ? GraphRecurrenceTestFixtures.Rule(0, 10, 3, lastStart: 29)
            : GraphRecurrenceTestFixtures.Rule(0, 40, 50, 1, hardEnd: 29);

        var rule = GraphRecurrencePreparation.Prepare(raw, GraphTimePolicy.Microseconds);
        var point = lastStartBound
            ? 30L
            : 25L;

        var request = GraphTickRange.Point(GraphRecurrenceTestFixtures.Utc(point));

        // Act
        var result = await GraphRecurrenceTestFixtures.DrainAsync(
            rule,
            request,
            cuts: null,
            batchSize: 2,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(result.Ranges);
        Assert.Equal(
            GraphRecurrenceTestFixtures.Utc(20),
            lastStartBound
                ? rule.Bounds.LastWindowStartUtc
                : rule.Bounds.AvailabilityEndUtc);

        Assert.Equal(point, request.StartInclusive);
        Assert.Equal(point + 1, result.Coverage.ProvenUntilExclusive);
        Assert.Equal(0, result.Retained);
    }
}
