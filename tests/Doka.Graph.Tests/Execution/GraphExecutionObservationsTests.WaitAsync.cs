namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionObservationsTests
{
    [Fact]
    public async Task WaitAsync_ConcurrentHeldOwners_KeepCounterAndLedgerLinearizationAndExactPeakDecomposition()
    {
        // Arrange
        const int owners = 16;
        var observations = new GraphExecutionObservations();
        var execution = Scope(observations, owners);
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = 0;
        var tasks = new Task[owners];
        var cancellationToken = TestContext.Current.CancellationToken;

        for (var index = 0; index < owners; index++)
        {
            var role = index % 2 == 0
                ? GraphRetainedRole.LabelPayload
                : GraphRetainedRole.ProjectionRow;

            tasks[index] = Task.Run(
                async () =>
                {
                    var acquired = false;

                    try
                    {
                        try
                        {
                            execution.Retain(1, role);
                            acquired = true;
                        }
                        finally
                        {
                            if (Interlocked.Increment(ref arrived) == owners)
                            {
                                held.TrySetResult();
                            }
                        }

                        await release.Task.WaitAsync(cancellationToken);
                    }
                    finally
                    {
                        if (acquired)
                        {
                            execution.Release(1, role);
                        }
                    }
                },
                cancellationToken);
        }

        GraphExecutionObservations.Snapshot snapshot;
        long? actual;

        // Act
        try
        {
            await held.Task.WaitAsync(cancellationToken);
            snapshot = observations.Capture();
            actual = execution.RetainedRecords;
        }
        finally
        {
            release.TrySetResult();
        }

        await Task.WhenAll(tasks);
        var final = observations.Capture();

        // Assert
        AssertLedger(snapshot, owners, owners);
        Assert.Equal(owners, actual);
        Assert.Equal(
            owners / 2,
            snapshot.Role(GraphRetainedRole.LabelPayload)
                .AtGlobalPeak);

        Assert.Equal(
            owners / 2,
            snapshot.Role(GraphRetainedRole.ProjectionRow)
                .AtGlobalPeak);

        Assert.Equal(owners, execution.PeakRetainedRecords);
        AssertLedger(final, 0, owners);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
