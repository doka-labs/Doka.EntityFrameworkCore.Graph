namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyContractTests
{
    [Fact]
    public async Task ReadAsync_CancellationDuringProjection_DoesNotCancelRequiredCursorRelease()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.Zero)]) { BeforeJourneyRead = canceled.Cancel };

        var execution = new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 10 }, canceled.Token);
        execution.Retain(1);
        var cursor = await source.OpenJourneyEdgesAsync(
            "S",
            GraphTraversalDirection.Forward,
            execution,
            canceled.Token);

        // Act
        var error = await Record.ExceptionAsync(async () => await cursor.ReadAsync(canceled.Token));
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.IsType<OperationCanceledException>(error, exactMatch: false);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.False(source.ReaderOpen);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_ProjectionAndCleanupFailures_RetainBothOriginalObjectsAndReleaseTheCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var primary = new InvalidOperationException("literal read failure");
        var cleanup = new InvalidOperationException("literal cleanup failure");
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.Zero)])
        {
            JourneyReadFailure = primary,
            JourneyDisposeFailure = cleanup,
        };

        var execution = Scope();
        execution.Retain(1);
        var cursor = await source.OpenJourneyEdgesAsync(
            "S",
            GraphTraversalDirection.Forward,
            execution,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(async () => await cursor.ReadAsync(cancellationToken));
        var combined = await GraphReadCleanup.CaptureAsync(cursor, error);
        execution.Release(1);

        // Assert
        var failures = Assert.IsType<AggregateException>(combined);
        Assert.Collection(
            failures.InnerExceptions,
            first => Assert.Same(primary, first),
            second => Assert.Same(cleanup, second));

        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.False(source.ReaderOpen);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_APartialAvailabilityBatch_DoesNotClaimDemandOrSourceEof()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var source =
            new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 1), new GraphJourneyTemporalRange(2, 3)]);

        var execution = Scope();
        execution.Retain(1);
        var cursor = await source.OpenAsync(new GraphTickRange(0, 4), execution, cancellationToken);

        // Act
        var first = await cursor.ReadAsync(1, cancellationToken);
        var firstCount = first?.Count;
        var firstWindow = first is { Count: > 0 }
            ? first[0]
            : (GraphJourneyTemporalRange?)null;

        var firstRetained = execution.RetainedRecords;
        var partial = cursor.Coverage;
        first?.Dispose();
        var afterFirstDispose = execution.RetainedRecords;
        var second = await cursor.ReadAsync(1, cancellationToken);
        var secondCount = second?.Count;
        var secondWindow = second is { Count: > 0 }
            ? second[0]
            : (GraphJourneyTemporalRange?)null;

        var secondRetained = execution.RetainedRecords;
        var complete = cursor.Coverage;
        second?.Dispose();
        var end = await cursor.ReadAsync(1, cancellationToken);
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.NotNull(first);
        Assert.Equal(1, firstCount);
        Assert.Equal((BigInteger)0, firstWindow?.StartInclusive);
        Assert.Equal((BigInteger)1, firstWindow?.EndExclusive);
        Assert.Equal(3, firstRetained);
        Assert.False(partial.IsComplete);
        Assert.False(partial.IsSourceExhausted);
        Assert.Equal(0, partial.ProvenUntilExclusive);
        Assert.Equal(1, afterFirstDispose);
        Assert.NotNull(second);
        Assert.Equal(1, secondCount);
        Assert.Equal((BigInteger)2, secondWindow?.StartInclusive);
        Assert.Equal((BigInteger)3, secondWindow?.EndExclusive);
        Assert.Equal(3, secondRetained);
        Assert.True(complete.IsComplete);
        Assert.True(complete.IsSourceExhausted);
        Assert.Equal(4, complete.ProvenUntilExclusive);
        Assert.Null(end);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_Zero_WorkAllowsRawProjectionButBlocksTheActualArcAttemptBeforeAdmission()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.Zero)]);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 0,
                MaxRetainedSearchStates = 10,
            },
            cancellationToken);

        execution.Retain(1);
        var cursor = await source.OpenJourneyEdgesAsync(
            "S",
            GraphTraversalDirection.Forward,
            execution,
            cancellationToken);

        // Act
        var batch = await cursor.ReadAsync(cancellationToken)
            ?? throw new InvalidOperationException("The unexamined projection is absent.");

        var arc = batch[0].Arc;
        var projectedWork = execution.ExaminedTransitions;
        var error = Record.Exception(() => GraphArcRules.Admit(
            source.Rules,
            source.NodeComparer,
            "S",
            GraphTraversalDirection.Forward,
            in arc,
            execution));

        batch.Dispose();
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(0, projectedWork);
        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.Equal(0, execution.ExaminedTransitions);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.False(arc.ExaminationAlreadyCharged);
    }

    [Fact]
    public async Task ReadAsync_APartialDurationBatch_RetainsEachActualContributionBeforeDemandEof()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(new GraphJourneyTemporalRange(0, 1), new GraphDurationFunction(2, 0, 1), 0),
            new GraphDurationContribution(new GraphJourneyTemporalRange(2, 3), new GraphDurationFunction(5, 0, 1), 2),
        ]);

        var execution = Scope();
        execution.Retain(1);
        var cursor = await source.OpenAsync(new GraphTickRange(0, 4), execution, cancellationToken);

        // Act
        var first = await cursor.ReadAsync(1, cancellationToken);
        var firstCount = first?.Count;
        var firstRow = first is { Count: > 0 }
            ? first[0]
            : (GraphDurationContribution?)null;

        var firstRetained = execution.RetainedRecords;
        var partial = cursor.Coverage;
        first?.Dispose();
        var afterFirstDispose = execution.RetainedRecords;
        var second = await cursor.ReadAsync(1, cancellationToken);
        var secondCount = second?.Count;
        var secondRow = second is { Count: > 0 }
            ? second[0]
            : (GraphDurationContribution?)null;

        var secondRetained = execution.RetainedRecords;
        var complete = cursor.Coverage;
        second?.Dispose();
        var end = await cursor.ReadAsync(1, cancellationToken);
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.NotNull(first);
        Assert.Equal(1, firstCount);
        Assert.Equal((BigInteger)0, firstRow?.Domain.StartInclusive);
        Assert.Equal((BigInteger)1, firstRow?.Domain.EndExclusive);
        Assert.Equal((Int128)2, firstRow?.Function.Intercept);
        Assert.Equal((BigInteger)0, firstRow?.OriginShift);
        Assert.Equal(3, firstRetained);
        Assert.Equal(1, afterFirstDispose);
        Assert.False(partial.IsComplete);
        Assert.False(partial.IsSourceExhausted);
        Assert.Equal(0, partial.ProvenUntilExclusive);
        Assert.NotNull(second);
        Assert.Equal(1, secondCount);
        Assert.Equal((BigInteger)2, secondRow?.Domain.StartInclusive);
        Assert.Equal((BigInteger)3, secondRow?.Domain.EndExclusive);
        Assert.Equal((Int128)5, secondRow?.Function.Intercept);
        Assert.Equal((BigInteger)2, secondRow?.OriginShift);
        Assert.Equal(3, secondRetained);
        Assert.True(complete.IsComplete);
        Assert.True(complete.IsSourceExhausted);
        Assert.Equal(4, complete.ProvenUntilExclusive);
        Assert.Null(end);
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadAsync_LiteralAvailability_WithholdsGlobalProofForAnOmittedWindowStartingAtK(
        bool emptyDemand
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var k = GraphTickRange.MaximumExclusive;
        var demand = new GraphTickRange(
            emptyDemand
                ? k
                : DateTime.MaxValue.Ticks,
            k);

        var source = new JourneyLiteralAvailability(
        [
            new GraphJourneyTemporalRange(0, k), new GraphJourneyTemporalRange(k, (BigInteger)k + 10),
        ]);

        var execution = Scope();
        execution.Retain(1);
        var cursor = await source.OpenAsync(demand, execution, cancellationToken);
        var initial = cursor.Coverage;

        // Act
        var first = await cursor.ReadAsync(1, cancellationToken);
        var firstCount = first?.Count ?? 0;
        var firstWindow = first is { Count: > 0 }
            ? first[0]
            : (GraphJourneyTemporalRange?)null;

        var firstCoverage = cursor.Coverage;
        var retainedDuringFirst = execution.RetainedRecords;
        first?.Dispose();
        var end = await cursor.ReadAsync(1, cancellationToken);
        var complete = cursor.Coverage;
        var progressError = Record.Exception(() =>
        {
            firstCoverage.ValidateProgress(demand, initial, first is null);
            complete.ValidateProgress(demand, firstCoverage, end is null);
        });

        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(
            emptyDemand
                ? 0
                : 1,
            firstCount);

        Assert.Equal(
            emptyDemand
                ? 1
                : 3,
            retainedDuringFirst);

        Assert.Equal(emptyDemand, firstCoverage.IsComplete);
        Assert.Null(progressError);
        Assert.Null(end);
        Assert.Equal(demand, complete.Requested);
        Assert.Equal(k, complete.ProvenUntilExclusive);
        Assert.True(complete.IsComplete);
        Assert.False(complete.IsSourceExhausted);
        Assert.False(complete.HasCompleteGlobalTailProof);
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);

        if (emptyDemand)
        {
            Assert.Null(first);
            Assert.Null(firstWindow);
        }
        else
        {
            Assert.NotNull(first);
            Assert.Equal((BigInteger)0, firstWindow?.StartInclusive);
            Assert.Equal((BigInteger)k, firstWindow?.EndExclusive);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadAsync_LiteralDuration_WithholdsGlobalProofForAnOmittedContributionStartingAtK(
        bool emptyDemand
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var k = GraphTickRange.MaximumExclusive;
        var demand = new GraphTickRange(
            emptyDemand
                ? k
                : DateTime.MaxValue.Ticks,
            k);

        var source = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(new GraphJourneyTemporalRange(0, k), new GraphDurationFunction(2, 0, 1), 0),
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(k, (BigInteger)k + 10),
                new GraphDurationFunction(3, 0, 1),
                k),
        ]);

        var execution = Scope();
        execution.Retain(1);
        var cursor = await source.OpenAsync(demand, execution, cancellationToken);
        var initial = cursor.Coverage;

        // Act
        var first = await cursor.ReadAsync(1, cancellationToken);
        var firstCount = first?.Count ?? 0;
        var firstRow = first is { Count: > 0 }
            ? first[0]
            : (GraphDurationContribution?)null;

        var firstCoverage = cursor.Coverage;
        var retainedDuringFirst = execution.RetainedRecords;
        first?.Dispose();
        var end = await cursor.ReadAsync(1, cancellationToken);
        var complete = cursor.Coverage;
        var progressError = Record.Exception(() =>
        {
            firstCoverage.ValidateProgress(demand, initial, first is null);
            complete.ValidateProgress(demand, firstCoverage, end is null);
        });

        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(
            emptyDemand
                ? 0
                : 1,
            firstCount);

        Assert.Equal(
            emptyDemand
                ? 1
                : 3,
            retainedDuringFirst);

        Assert.Equal(emptyDemand, firstCoverage.IsComplete);
        Assert.Null(progressError);
        Assert.Null(end);
        Assert.Equal(demand, complete.Requested);
        Assert.Equal(k, complete.ProvenUntilExclusive);
        Assert.True(complete.IsComplete);
        Assert.False(complete.IsSourceExhausted);
        Assert.False(complete.HasCompleteGlobalTailProof);
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);

        if (emptyDemand)
        {
            Assert.Null(first);
            Assert.Null(firstRow);
        }
        else
        {
            Assert.NotNull(first);
            Assert.Equal((BigInteger)0, firstRow?.Domain.StartInclusive);
            Assert.Equal((BigInteger)k, firstRow?.Domain.EndExclusive);
            Assert.Equal((Int128)2, firstRow?.Function.Intercept);
            Assert.Equal((BigInteger)0, firstRow?.OriginShift);
        }
    }
}
