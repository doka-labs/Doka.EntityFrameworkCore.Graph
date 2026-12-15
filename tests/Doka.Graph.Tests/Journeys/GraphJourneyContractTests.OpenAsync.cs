namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyContractTests
{
    [Fact]
    public async Task OpenAsync_DurationProjection_RetainsTrueDomainAndPhaseInsteadOfUsingTheDemandStart()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(100, 110),
                new GraphDurationFunction(0, 1, 1),
                100),
        ]);

        var execution = Scope();
        execution.Retain(1);

        // Act
        var cursor = await source.OpenAsync(new GraphTickRange(102, 104), execution, cancellationToken);

        var batch = await cursor.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The literal duration contribution is absent.");

        var contribution = batch[0];
        var coverage = cursor.Coverage;
        batch.Dispose();
        var end = await cursor.ReadAsync(1, cancellationToken);
        await cursor.DisposeAsync();
        execution.Release(1);
        var raw = contribution.Function.Intercept
            + contribution.Function.ChangeTicks * (102 - contribution.OriginShift);

        // Assert
        Assert.Equal((BigInteger)100, contribution.Domain.StartInclusive);
        Assert.Equal((BigInteger)110, contribution.Domain.EndExclusive);
        Assert.Equal(100, contribution.OriginShift);
        Assert.Equal(2, raw);
        Assert.True(coverage.IsComplete);
        Assert.Equal(104, coverage.ProvenUntilExclusive);
        Assert.Null(end);
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task OpenAsync_AnOperationallyFullFiniteKWindow_CannotSupplyTheUnboundedTranslationFact()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var source =
            new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, GraphTickRange.MaximumExclusive)]);

        var graph = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", source)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.Zero)]);

        var execution = Scope();
        execution.Retain(1);
        var demand = new GraphTickRange(DateTime.MaxValue.Ticks, GraphTickRange.MaximumExclusive);

        // Act
        var cursor = await source.OpenAsync(demand, execution, cancellationToken);

        var batch = await cursor.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The finite endpoint window is absent.");

        var window = batch[0];
        batch.Dispose();
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal((BigInteger)GraphTickRange.MaximumExclusive, window.EndExclusive);
        Assert.False(window.IsUnbounded);
        Assert.False(source.IsUnbounded);
        Assert.False(graph.IsTimeTranslationInvariant);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false, "finite")]
    [InlineData(true, "finite")]
    [InlineData(false, "empty-source")]
    [InlineData(true, "empty-source")]
    [InlineData(false, "empty-demand-past")]
    [InlineData(true, "empty-demand-past")]
    [InlineData(false, "handed-tail")]
    [InlineData(true, "handed-tail")]
    public async Task OpenAsync_Literal_CompleteFiniteOrEmptySourcesKeepTheirQualifiedGlobalProof(
        bool duration,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var k = GraphTickRange.MaximumExclusive;
        var windows = LiteralProfileWindows(profile, k);
        var demand = LiteralProfileDemand(profile, k);
        var contributions = ConstantContributions(windows);
        var availability = new JourneyLiteralAvailability(windows);
        var durations = new JourneyLiteralDurations(contributions);
        var execution = Scope();
        execution.Retain(1);
        int count;
        long? retainedDuringBatch;
        GraphJourneyTemporalCoverage complete;
        Exception? progressError;
        bool hasEof;

        // Act
        if (duration)
        {
            var cursor = await durations.OpenAsync(demand, execution, cancellationToken);
            var initial = cursor.Coverage;
            var batch = await cursor.ReadAsync(1, cancellationToken);
            count = batch?.Count ?? 0;
            retainedDuringBatch = execution.RetainedRecords;
            var firstCoverage = cursor.Coverage;
            batch?.Dispose();
            var end = await cursor.ReadAsync(1, cancellationToken);
            complete = cursor.Coverage;
            hasEof = end is null;
            progressError = Record.Exception(() =>
            {
                firstCoverage.ValidateProgress(demand, initial, batch is null);
                complete.ValidateProgress(demand, firstCoverage, hasEof);
            });

            await cursor.DisposeAsync();
        }
        else
        {
            var cursor = await availability.OpenAsync(demand, execution, cancellationToken);
            var initial = cursor.Coverage;
            var batch = await cursor.ReadAsync(1, cancellationToken);
            count = batch?.Count ?? 0;
            retainedDuringBatch = execution.RetainedRecords;
            var firstCoverage = cursor.Coverage;
            batch?.Dispose();
            var end = await cursor.ReadAsync(1, cancellationToken);
            complete = cursor.Coverage;
            hasEof = end is null;
            progressError = Record.Exception(() =>
            {
                firstCoverage.ValidateProgress(demand, initial, batch is null);
                complete.ValidateProgress(demand, firstCoverage, hasEof);
            });

            await cursor.DisposeAsync();
        }

        execution.Release(1);

        // Assert
        var expectedCount = profile is "finite" or "handed-tail"
            ? 1
            : 0;

        Assert.Equal(expectedCount, count);
        Assert.Equal(
            expectedCount == 1
                ? 3
                : 1,
            retainedDuringBatch);

        Assert.Null(progressError);
        Assert.True(hasEof);
        Assert.Equal(demand, complete.Requested);
        Assert.Equal(demand.EndExclusive, complete.ProvenUntilExclusive);
        Assert.True(complete.IsComplete);
        Assert.True(complete.IsSourceExhausted);
        Assert.True(complete.HasCompleteGlobalTailProof);
        Assert.Equal(0, availability.LiveCursors);
        Assert.Equal(0, durations.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);
    }

    private static GraphJourneyTemporalRange[] LiteralProfileWindows(
        string profile,
        long k
    ) => profile switch
    {
        "finite" => [new GraphJourneyTemporalRange(0, 1)],
        "empty-source" => [],
        "empty-demand-past" => [new GraphJourneyTemporalRange(0, k)],
        "handed-tail" => [new GraphJourneyTemporalRange(0, (BigInteger)k + 10)],
        _ => throw new ArgumentOutOfRangeException(nameof(profile)),
    };

    private static GraphTickRange LiteralProfileDemand(
        string profile,
        long k
    ) => profile switch
    {
        "empty-demand-past" => new GraphTickRange(k, k),
        "handed-tail" => new GraphTickRange(DateTime.MaxValue.Ticks, k),
        _ => new GraphTickRange(0, 4),
    };

    private static GraphDurationContribution[] ConstantContributions(
        GraphJourneyTemporalRange[] windows
    )
    {
        var contributions = new GraphDurationContribution[windows.Length];

        for (var index = 0; index < windows.Length; index++)
        {
            contributions[index] = new GraphDurationContribution(windows[index], new GraphDurationFunction(2, 0, 1), 0);
        }

        return contributions;
    }
}
