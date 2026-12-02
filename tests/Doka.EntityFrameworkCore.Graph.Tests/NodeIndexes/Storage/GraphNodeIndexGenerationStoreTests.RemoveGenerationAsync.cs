namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexGenerationStoreTests
{
    /// <summary>Retirement and explicit drop remove only derived index data.</summary>
    [Fact]
    public async Task RemoveGenerationAsync_RetireOldThen_DropLeavesNoPrivateGenerationHistory()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        await fixture.Store.WriteGenerationAsync(first, 0, 1, Rows(Point(0, 1, 2)), cancellationToken);
        await fixture.Store.TryPublishAsync(null, first, cancellationToken);
        await fixture.Store.WriteGenerationAsync(second, null, 0, Rows(), cancellationToken);
        await fixture.Store.TryPublishAsync(first, second, cancellationToken);

        // Act
        await fixture.Store.RemoveGenerationAsync(first, cancellationToken);
        var retired = await fixture.Store.ReadNodeAsync(first, 0, cancellationToken);
        await fixture.Store.DropAsync(cancellationToken);
        var active = await fixture.Store.ReadActiveAsync(cancellationToken);
        var history = await fixture
            .Context
            .Set<Dictionary<string, object>>(fixture.Tables.GenerationEntityName)
            .CountAsync(cancellationToken);

        // Assert
        Assert.Null(retired);
        Assert.Null(active);
        Assert.Equal(0, history);
    }
}
