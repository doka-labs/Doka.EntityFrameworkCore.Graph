namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionObservationsTests
{
    internal static void AssertLedger(
        GraphExecutionObservations.Snapshot snapshot,
        long current,
        long peak
    )
    {
        Assert.True(snapshot.IsValid, snapshot.Invalidity.ToString());
        Assert.Equal(current, snapshot.ObservedRetained);
        Assert.Equal(peak, snapshot.ObservedPeak);
        Assert.Equal(current, snapshot.Acquired - snapshot.Released);
        long currentSum = 0;
        long peakSum = 0;

        foreach (var role in snapshot.Roles)
        {
            Assert.Equal(role.Current, role.Acquired - role.Released);
            Assert.True(role.Peak >= role.Current);
            currentSum += role.Current;
            peakSum += role.AtGlobalPeak;
        }

        Assert.Equal(current, currentSum);
        Assert.Equal(peak, peakSum);
    }

    private static GraphExecutionScope Scope(
        GraphExecutionObservations observations,
        long? limit
    ) => new(
        new GraphQueryOptions { MaxRetainedSearchStates = limit },
        observations: observations,
        timeProvider: null,
        cancellationToken: TestContext.Current.CancellationToken);
}
