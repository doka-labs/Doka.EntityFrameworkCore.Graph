namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderMutationTests
{
    /// <summary>Observes cancellation between source demands without publishing another item.</summary>
    [Fact]
    public async Task CancelAsync_AsyncInput_RejectsCancellationBetweenDemands()
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        int[] values = [1, 2];
        await using var cursor = Stream(values, cancellation.Token)
            .GetAsyncEnumerator(cancellation.Token);

        var first = await cursor.MoveNextAsync();

        // Act
        await cancellation.CancelAsync();
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cursor
            .MoveNextAsync()
            .AsTask());

        // Assert
        Assert.True(first);
        Assert.Equal(cancellation.Token, failure.CancellationToken);
    }
}
