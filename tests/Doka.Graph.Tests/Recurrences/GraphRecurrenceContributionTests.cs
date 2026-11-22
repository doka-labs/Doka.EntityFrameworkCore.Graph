namespace Doka.Graph.Tests;

public sealed class GraphRecurrenceContributionTests
{
    public static IEnumerable<TheoryDataRow<int, int, int, int>> ContributionCases()
    {
        for (var width = 1; width <= 4; width++)
        {
            for (var period = 1; period <= 5; period++)
            {
                for (var count = 1; count <= 4; count++)
                {
                    for (var cutKind = 0; cutKind < 4; cutKind++)
                    {
                        yield return new TheoryDataRow<int, int, int, int>(width, period, count, cutKind);
                    }
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(ContributionCases))]
    public async Task DrainAsync_BoundedContributions_MatchIndependentOccurrenceAndExceptionTickSets(
        int width,
        int period,
        int count,
        int cutKind
    )
    {
        // Arrange
        var cuts = cutKind switch
        {
            0 => GraphWindowSet.Empty,
            1 => GraphRecurrenceTestFixtures.Cuts(0, 2),
            2 => GraphRecurrenceTestFixtures.Cuts(2, 4, 7, 9),
            _ => GraphRecurrenceTestFixtures.Cuts(0, 12),
        };

        var rule = GraphRecurrencePreparation.Prepare(
            GraphRecurrenceTestFixtures.Rule(0, width, period, count, 5, 10));

        var expected = GraphRecurrenceTestFixtures.ExplicitOracle(
            0,
            width,
            period,
            count,
            5,
            10,
            cuts);

        // Act
        var result = await GraphRecurrenceTestFixtures.DrainAsync(
            rule,
            new GraphTickRange(0, 12),
            cuts,
            1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, GraphRecurrenceTestFixtures.Points(result.Ranges, 12));
        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(0, result.Retained);

        for (var index = 1; index < result.Ranges.Length; index++)
        {
            Assert.True(result.Ranges[index - 1].EndExclusive < result.Ranges[index].StartInclusive);
        }
    }

    [Theory]
    [InlineData(0, 3, 10)]
    [InlineData(1, 0, 3)]
    [InlineData(2, 0, 0)]
    [InlineData(3, 0, 10)]
    public async Task DrainAsync_NullableExceptionBounds_AreClippedAgainstActualNonemptyCoverage(
        int cutKind,
        long expectedStart,
        long expectedEnd
    )
    {
        // Arrange
        var cut = cutKind switch
        {
            0 => new GraphTimeWindow(null, GraphRecurrenceTestFixtures.Utc(3)),
            1 => new GraphTimeWindow(GraphRecurrenceTestFixtures.Utc(3), null),
            2 => new GraphTimeWindow(null, null),
            _ => new GraphTimeWindow(null, GraphRecurrenceTestFixtures.Utc(0)),
        };

        var cuts = GraphWindowSet.Create([cut]);
        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 10, 20, 1));

        // Act
        var result = await GraphRecurrenceTestFixtures.DrainAsync(
            rule,
            new GraphTickRange(0, 12),
            cuts,
            1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        if (expectedStart == expectedEnd)
        {
            Assert.Empty(result.Ranges);
        }
        else
        {
            Assert.Equal(new GraphTickRange(expectedStart, expectedEnd), Assert.Single(result.Ranges));
        }

        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(0, result.Retained);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DrainAsync_FiniteMaximumException_EndDiffersFromAGenuinelyUnboundedEnd(
        bool infiniteEnd
    )
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var cut = new GraphTimeWindow(
            GraphRecurrenceTestFixtures.Utc(0),
            infiniteEnd
                ? null
                : GraphRecurrenceTestFixtures.Utc(maximum));

        var cuts = GraphWindowSet.Create([cut]);
        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, maximum, 1, 2));
        var request = new GraphTickRange(maximum, maximum + 1);

        // Act
        var result = await GraphRecurrenceTestFixtures.DrainAsync(
            rule,
            request,
            cuts,
            1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        if (infiniteEnd)
        {
            Assert.Empty(result.Ranges);
        }
        else
        {
            Assert.Equal(request, Assert.Single(result.Ranges));
        }

        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(maximum + 1, result.Coverage.ProvenUntilExclusive);
        Assert.Equal(0, result.Retained);
    }

    [Fact]
    public async Task DrainAsync_ExcludingTheFirstSelectedOccurrence_DoesNotRefillCount()
    {
        // Arrange
        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 2, 4, 2));
        var cuts = GraphRecurrenceTestFixtures.Cuts(0, 2);

        // Act
        var result = await GraphRecurrenceTestFixtures.DrainAsync(
            rule,
            new GraphTickRange(0, 12),
            cuts,
            batchSize: 2,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new GraphTickRange(4, 6), Assert.Single(result.Ranges));
    }

    [Fact]
    public async Task DrainAsync_Exception_SkipCannotCreateAReplacementBeyondTheAbsoluteCountPrefix()
    {
        // Arrange
        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 1, 4, 2));
        var cuts = GraphRecurrenceTestFixtures.Cuts(0, 6);

        // Act
        var result = await GraphRecurrenceTestFixtures.DrainAsync(
            rule,
            new GraphTickRange(0, 12),
            cuts,
            1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(result.Ranges);
        Assert.True(result.Coverage.IsComplete);
        Assert.Equal(12, result.Coverage.ProvenUntilExclusive);
        Assert.Equal(0, result.Retained);
    }

    [Fact]
    public async Task DrainAsync_OriginalStartBound_DoesNotRejectALaterExceptionFragmentStart()
    {
        // Arrange
        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 12, 20, 1, 5));
        var cuts = GraphRecurrenceTestFixtures.Cuts(0, 10);

        // Act
        var result = await GraphRecurrenceTestFixtures.DrainAsync(
            rule,
            new GraphTickRange(0, 12),
            cuts,
            batchSize: 2,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new GraphTickRange(10, 12), Assert.Single(result.Ranges));
    }

    [Fact]
    public async Task DrainAsync_QueryAfterLastOriginalStart_StillFindsTheEarlierLongWindow()
    {
        // Arrange
        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(9, 12, 20, 1, 9));

        // Act
        var result = await GraphRecurrenceTestFixtures.DrainAsync(
            rule,
            new GraphTickRange(10, 11),
            cuts: null,
            batchSize: 2,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new GraphTickRange(10, 11), Assert.Single(result.Ranges));
    }

    [Fact]
    public async Task DrainAsync_IndependentBounds_MayHaveDifferentOrderWithoutBeingInvalidConfiguration()
    {
        // Arrange
        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(9, 12, 20, 1, 11, 10));

        // Act
        var result = await GraphRecurrenceTestFixtures.DrainAsync(
            rule,
            new GraphTickRange(0, 15),
            cuts: null,
            batchSize: 2,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new GraphTickRange(9, 10), Assert.Single(result.Ranges));
        Assert.Equal(15, result.Coverage.ProvenUntilExclusive);
    }

    [Fact]
    public async Task CollectAsync_OverlappingSourceRanges_AreCoalescedBeforeTheForwardExceptionReaderAdvances()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var source = new ProbeRecurrenceRanges(
            new GraphRecurrenceSegment(0, 8),
            new GraphRecurrenceSegment(4, 12),
            new GraphRecurrenceSegment(12, 14));

        var request = new GraphTickRange(0, 15);
        var cursor = new GraphRecurrenceCursor(
            source,
            request,
            request,
            execution,
            new GraphWindowSetExceptionSource(GraphRecurrenceTestFixtures.Cuts(5, 6, 10, 11), 1));

        // Act
        var result = await GraphRecurrenceTestFixtures.CollectAsync(
            cursor,
            1,
            cancellationToken: TestContext.Current.CancellationToken);

        await cursor.DisposeAsync();

        // Assert
        Assert.Equal(new[] { new GraphTickRange(0, 5), new GraphTickRange(6, 10), new GraphTickRange(11, 14) }, result);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(1, source.DisposeCalls);
    }

    [Fact]
    public async Task CollectAsync_HugeFullyExcludedIndex_RunIsSkippedByProofRatherThanReplayed()
    {
        // Arrange
        const long end = 1_000_000_000_000_000;
        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 1, 2));
        var request = new GraphTickRange(0, end);
        var source = new ProbeRecurrenceRanges(new UtcPeriodCursor(rule, request)) { MaximumReads = 20 };
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 32 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var cursor = new GraphRecurrenceCursor(
            source,
            request,
            request,
            execution,
            new GraphWindowSetExceptionSource(GraphRecurrenceTestFixtures.Cuts(0, end - 2), 1));

        // Act
        var result = await GraphRecurrenceTestFixtures.CollectAsync(
            cursor,
            1,
            cancellationToken: TestContext.Current.CancellationToken);

        await cursor.DisposeAsync();

        // Assert
        Assert.Equal(new GraphTickRange(end - 2, end - 1), Assert.Single(result));
        Assert.InRange(source.ReadCalls, 1, 4);
        Assert.True(source.SkipCalls > 0);
        Assert.True(cursor.Coverage.IsComplete);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadNextAsync_SourceOrderViolation_IsAnErrorAndReleasesBothOwnedRecords()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 16 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var source = new ProbeRecurrenceRanges(
            new GraphRecurrenceSegment(10, 12),
            new GraphRecurrenceSegment(5, 8));

        var request = new GraphTickRange(0, 20);
        var cursor = new GraphRecurrenceCursor(source, request, request, execution);

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await cursor.ReadNextAsync(1, TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(1, source.DisposeCalls);
        Assert.False(cursor.Coverage.IsComplete);
        Assert.Equal(0, cursor.Coverage.ProvenUntilExclusive);
    }

    [Fact]
    public async Task DrainAsync_RuleOwnedExceptions_DoNotRemoveAnotherSourcesContribution()
    {
        // Arrange
        var first = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 5, 10, 1));
        var second = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(2, 4, 10, 1));
        var request = new GraphTickRange(0, 6);
        var cuts = GraphRecurrenceTestFixtures.Cuts(0, 5);

        // Act
        var firstResult = await GraphRecurrenceTestFixtures.DrainAsync(
            first,
            request,
            cuts,
            batchSize: 2,
            cancellationToken: TestContext.Current.CancellationToken);

        var secondResult = await GraphRecurrenceTestFixtures.DrainAsync(
            second,
            request,
            cuts: null,
            batchSize: 2,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(firstResult.Ranges);
        Assert.Equal(new GraphTickRange(2, 4), Assert.Single(secondResult.Ranges));
    }
}
