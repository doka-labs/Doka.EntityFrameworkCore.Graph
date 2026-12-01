namespace Doka.Graph.Tests;

public sealed partial class GraphExecutionScopeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WaitAsync_ConcurrentHeldOwners_PublishTheirExactCombinedPeakBeforeTheyRelease(
        bool mixed
    )
    {
        // Arrange
        const int owners = 32;
        var counts = new int[owners];
        var total = 0;

        for (var index = 0; index < owners; index++)
        {
            counts[index] = mixed
                ? index % 3 + 1
                : 1;

            total += counts[index];
        }

        var cancellationToken = TestContext.Current.CancellationToken;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = total },
            timeProvider: null,
            observations: null,
            cancellationToken: cancellationToken);

        var arrived = 0;
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = new Task[owners];

        for (var index = 0; index < owners; index++)
        {
            var count = counts[index];
            tasks[index] = Task.Run(
                async () =>
                {
                    var acquired = false;

                    try
                    {
                        try
                        {
                            execution.Retain(count);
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
                            execution.Release(count);
                        }
                    }
                },
                cancellationToken);
        }

        long? heldRecords;
        long? heldPeak;

        // Act
        try
        {
            await held.Task.WaitAsync(cancellationToken);
            heldRecords = execution.RetainedRecords;
            heldPeak = execution.PeakRetainedRecords;
        }
        finally
        {
            release.TrySetResult();
        }

        await Task.WhenAll(tasks);

        // Assert
        Assert.Equal(total, heldRecords);
        Assert.Equal(total, heldPeak);
        Assert.Equal(total, execution.PeakRetainedRecords);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
