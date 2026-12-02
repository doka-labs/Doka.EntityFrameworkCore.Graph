namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexGenerationStoreTests
{
    /// <summary>Generation identity alone cannot cross the stored graph-coordinate domain.</summary>
    [Fact]
    public async Task ReadNodeAsync_ForeignGraph_CannotReadOrPublishAnotherGraphsGeneration()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.CreateAsync(cancellationToken);
        var generation = Guid.NewGuid();
        await fixture.Store.WriteGenerationAsync(generation, 0, 1, Rows(Point(0, 1, 2)), cancellationToken);
        await fixture.Store.TryPublishAsync(null, generation, cancellationToken);
        var other = new GraphNodeIndexGenerationStore<long>(
            fixture.Binding,
            fixture.Index,
            GraphInstanceKey.Of(2),
            fixture.Session);

        // Act
        var foreignNode = await other.ReadNodeAsync(generation, 0, cancellationToken);
        var foreignGeneration = await other.ReadActiveAsync(cancellationToken);
        var publication = await Record.ExceptionAsync(async () =>
            await other.TryPublishAsync(null, generation, cancellationToken));

        // Assert
        Assert.Null(foreignNode);
        Assert.Null(foreignGeneration);
        Assert.IsType<GraphQueryException>(publication);
    }
}
