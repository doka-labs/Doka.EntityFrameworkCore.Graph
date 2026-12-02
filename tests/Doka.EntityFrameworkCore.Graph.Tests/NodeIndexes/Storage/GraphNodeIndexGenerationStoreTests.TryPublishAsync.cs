namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexGenerationStoreTests
{
    /// <summary>Rejects stale compare/publish claims and refuses to remove the active generation.</summary>
    [Fact]
    public async Task TryPublishAsync_StalePublicationAndActiveRetirement_CannotReplaceTheOwner()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        await fixture.Store.WriteGenerationAsync(first, 0, 1, Rows(Point(0, 1, 1)), cancellationToken);
        await fixture.Store.TryPublishAsync(null, first, cancellationToken);
        await fixture.Store.WriteGenerationAsync(second, 0, 1, Rows(Point(0, 1, 2)), cancellationToken);

        // Act
        var stale = await fixture.Store.TryPublishAsync(null, second, cancellationToken);
        var retirement = await Record.ExceptionAsync(async () =>
            await fixture.Store.RemoveGenerationAsync(first, cancellationToken));

        var active = await fixture.Store.ReadActiveAsync(cancellationToken);

        // Assert
        Assert.False(stale);
        Assert.IsType<GraphQueryException>(retirement);
        Assert.Equal(first, active!.Generation);
    }
}
