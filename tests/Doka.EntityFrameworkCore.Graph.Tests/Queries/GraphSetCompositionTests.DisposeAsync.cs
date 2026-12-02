namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphSetCompositionTests
{
    [Fact]
    public async Task DisposeAsync_SharedReadOwner_IsCreatedOnceAndAllCleanupRunsWhenOneOwnerFails()
    {
        // Arrange
        var context = new GraphQueryReadContext(new GraphQueryOptions(), CancellationToken.None);
        var key = new object();
        var cleanup = new InvalidOperationException("native cleanup witness");
        List<string> events = [];
        var first = context.GetOrCreate(key, () => new Owner("first", events));
        var borrowed = context.GetOrCreate<Owner>(key, () => throw new InvalidOperationException("must not construct"));
        context.GetOrCreate(new object(), () => new Owner("second", events, cleanup));

        // Act
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => context
            .DisposeAsync()
            .AsTask());

        await context.DisposeAsync();

        // Assert
        Assert.Same(first, borrowed);
        Assert.Same(cleanup, failure);
        Assert.Equal(["second", "first"], events);
        Assert.Throws<ObjectDisposedException>(() => context.GetOrCreate(key, () => first));
    }
}
