namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderMutationTests
{
    /// <summary>Rejects cancellation before publishing an asynchronous source's first item.</summary>
    [Fact]
    public async Task MoveNextAsync_AsyncInput_RejectsCancellationBeforeFirstDemand()
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        int[] values = [1, 2];
        await cancellation.CancelAsync();
        await using var cursor = Stream(values, cancellation.Token)
            .GetAsyncEnumerator(cancellation.Token);

        // Act
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cursor
            .MoveNextAsync()
            .AsTask());

        // Assert
        Assert.Equal(cancellation.Token, failure.CancellationToken);
    }
}
