namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyContractTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Retain_TemporalDemands_ReopenInReverseAbsoluteOrderWithoutLosingEarlierFacts(
        bool duration
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var execution = Scope();
        var availability = new JourneyLiteralAvailability(
        [
            new GraphJourneyTemporalRange(0, 1), new GraphJourneyTemporalRange(100, 101),
        ]);

        var durations = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(new GraphJourneyTemporalRange(0, 1), new GraphDurationFunction(2, 0, 1), 0),
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(100, 101),
                new GraphDurationFunction(1, 0, 1),
                100),
        ]);

        List<BigInteger?> starts = [];
        List<bool> complete = [];

        // Act
        foreach (var demand in new[] { new GraphTickRange(100, 101), new GraphTickRange(0, 1) })
        {
            execution.Retain(1);

            if (duration)
            {
                var cursor = await durations.OpenAsync(demand, execution, cancellationToken);
                var batch = await cursor.ReadAsync(1, cancellationToken)
                    ?? throw new InvalidOperationException("The requested duration contribution is absent.");

                starts.Add(batch[0].Domain.StartInclusive);
                batch.Dispose();
                await cursor.ReadAsync(1, cancellationToken);
                complete.Add(cursor.Coverage.IsComplete);
                await cursor.DisposeAsync();
            }
            else
            {
                var cursor = await availability.OpenAsync(demand, execution, cancellationToken);
                var batch = await cursor.ReadAsync(1, cancellationToken)
                    ?? throw new InvalidOperationException("The requested availability window is absent.");

                starts.Add(batch[0].StartInclusive);
                batch.Dispose();
                await cursor.ReadAsync(1, cancellationToken);
                complete.Add(cursor.Coverage.IsComplete);
                await cursor.DisposeAsync();
            }

            execution.Release(1);
        }

        // Assert
        Assert.Equal(new BigInteger?[] { 100, 0 }, starts);
        Assert.All(complete, Assert.True);
        Assert.Equal(
            2,
            duration
                ? durations.OpenCalls
                : availability.OpenCalls);

        Assert.Equal(0, durations.LiveCursors);
        Assert.Equal(0, availability.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, execution.ExaminedTransitions);
    }
}
