namespace Doka.Graph.Tests;

public sealed class UtcPeriodCursorTests
{
    public static IEnumerable<TheoryDataRow<int, int, int, int, int, int>> FiniteCases()
    {
        for (var start = 0; start < 3; start++)
        {
            for (var width = 1; width <= 3; width++)
            {
                for (var period = 1; period <= 4; period++)
                {
                    for (var count = 1; count <= 3; count++)
                    {
                        foreach (var lastStart in new[] { -1, 0, 5 })
                        {
                            foreach (var hardEnd in new[] { -1, 3, 8 })
                            {
                                yield return new TheoryDataRow<int, int, int, int, int, int>(
                                    start,
                                    width,
                                    period,
                                    count,
                                    lastStart,
                                    hardEnd);
                            }
                        }
                    }
                }
            }
        }
    }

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

    [Fact]
    public void ReadNext_LateTinyCoverage_JumpsToAbsoluteOccurrenceWithoutPrefixIteration()
    {
        // Arrange
        const long point = 3_000_000_000_000_000_000;
        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 1, 2));
        using var source = new UtcPeriodCursor(rule, new GraphTickRange(point, point + 1));

        // Act
        var result = source.ReadNext();

        // Assert
        Assert.Equal((Int128)point, result.Start);
        Assert.Equal((Int128)point + 1, result.End);
        Assert.False(source.HasNext);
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

    [Theory]
    [InlineData(-7, 3, -3)]
    [InlineData(-6, 3, -2)]
    [InlineData(-1, 3, -1)]
    [InlineData(0, 3, 0)]
    [InlineData(7, 3, 2)]
    public void FloorDivide_IndexDivision_UsesMathematicalFloorForNegativeDifferences(
        long numerator,
        long denominator,
        long expected
    )
    {
        // Arrange
        var input = (Int128)numerator;

        // Act
        var result = GraphRecurrenceContribution.FloorDivide(input, denominator);

        // Assert
        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task ReadNextAsync_LastOriginalStartBeforeTheFirstWindow_ProvesEmptyWithoutRetainedRecords()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 0 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(10, 11, 7, lastStart: 9));
        var cursor = rule.Open(new GraphTickRange(0, 20), execution);

        // Act
        var batch = await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken);
        await cursor.DisposeAsync();

        // Assert
        Assert.Null(batch);
        Assert.True(cursor.Coverage.IsComplete);
        Assert.Equal(20, cursor.Coverage.ProvenUntilExclusive);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Prepare_NonpositivePeriod_IsClassifiedBeforeExecution(
        long period
    )
    {
        // Arrange
        var raw = GraphRecurrenceTestFixtures.Rule(0, 1, period);

        // Act
        var error = Record.Exception(() => GraphRecurrencePreparation.Prepare(raw));

        // Assert
        var invalid = Assert.IsType<GraphRecurrenceException>(error);
        Assert.Equal(GraphRecurrenceFailureReason.InvalidPeriod, invalid.Reason);
        Assert.Equal("rule", invalid.ParamName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Prepare_NonpositiveCount_IsClassifiedBeforeLaterBoundsCanHideIt(
        long count
    )
    {
        // Arrange
        var raw = GraphRecurrenceTestFixtures.Rule(10, 11, 1, count, lastStart: 0);

        // Act
        var error = Record.Exception(() => GraphRecurrencePreparation.Prepare(raw));

        // Assert
        var invalid = Assert.IsType<GraphRecurrenceException>(error);
        Assert.Equal(GraphRecurrenceFailureReason.InvalidOccurrenceCount, invalid.Reason);
        Assert.Equal("count", invalid.ParamName);
    }

    [Theory]
    [InlineData(1, 1, GraphTimeFailureReason.EmptyWindow)]
    [InlineData(2, 1, GraphTimeFailureReason.ReversedWindow)]
    [InlineData(1, 2, GraphTimeFailureReason.CollapsedWindow)]
    public void Prepare_RawWindowValidation_RemainsOwnedByTimePolicy(
        long start,
        long end,
        GraphTimeFailureReason expected
    )
    {
        // Arrange
        var raw = GraphRecurrenceTestFixtures.Rule(start, end, 20);

        // Act
        var error = Record.Exception(() => GraphRecurrencePreparation.Prepare(raw, GraphTimePolicy.Microseconds));

        // Assert
        Assert.Equal(
            expected,
            Assert.IsType<GraphTimeException>(error)
                .Reason);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Prepare_StrictStoredPrecision_RejectsFineBoundsAtTheActualPreparationBoundary(
        bool lastStartBound
    )
    {
        // Arrange
        var raw = lastStartBound
            ? GraphRecurrenceTestFixtures.Rule(0, 10, 3, lastStart: 29)
            : GraphRecurrenceTestFixtures.Rule(0, 10, 3, hardEnd: 29);

        var policy = new GraphTimePolicy(GraphTimePrecision.Microseconds, GraphTimePrecisionLoss.Reject);

        // Act
        var error = Record.Exception(() => GraphRecurrencePreparation.Prepare(raw, policy));

        // Assert
        var failure = Assert.IsType<GraphTimeException>(error);
        Assert.Equal(GraphTimeFailureReason.PrecisionLoss, failure.Reason);
        Assert.Equal(GraphRecurrenceTestFixtures.Utc(29), failure.OriginalValue);
        Assert.Equal(GraphRecurrenceTestFixtures.Utc(20), failure.EffectiveValue);
    }

    [Fact]
    public void Prepare_StoredFieldConverter_RunsOncePerNonUtcFieldAndIsNotRetainedInTheDescriptor()
    {
        // Arrange
        var calls = 0;
        var policy = new GraphTimePolicy(
            inputConverter: value =>
            {
                calls++;

                return new DateTime(value.Ticks + 100, DateTimeKind.Utc);
            });

        var raw = new GraphRecurrence.UtcPeriodic(
            new GraphTimeWindow(new DateTime(1), new DateTime(11)),
            TimeSpan.FromTicks(20),
            new GraphRecurrenceBounds(2, new DateTime(21), new DateTime(31)));

        // Act
        var rule = GraphRecurrencePreparation.Prepare(raw, policy);

        // Assert
        Assert.Equal(4, calls);
        Assert.Equal(GraphRecurrenceTestFixtures.Utc(101), rule.FirstWindow.Start);
        Assert.Equal(GraphRecurrenceTestFixtures.Utc(111), rule.FirstWindow.End);
        Assert.Equal(GraphRecurrenceTestFixtures.Utc(121), rule.Bounds.LastWindowStartUtc);
        Assert.Equal(GraphRecurrenceTestFixtures.Utc(131), rule.Bounds.AvailabilityEndUtc);
    }
}
