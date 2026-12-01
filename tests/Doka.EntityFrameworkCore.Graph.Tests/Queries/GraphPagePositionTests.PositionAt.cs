namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphPagePositionTests
{
    [Fact]
    public void PositionAt_HostShortenedPage_UsesItsActualOutputBoundary()
    {
        // Arrange
        var positions = new[]
        {
            new GraphPagePosition("query:order", [10L]),
            new GraphPagePosition("query:order", [20L]),
            new GraphPagePosition("query:order", [30L]),
        };

        var page = new GraphPage<string>(["same", "same", "same"], 83, positions);

        // Act
        var boundary = page.PositionAt(1);

        // Assert
        Assert.Equal(20L, boundary.Values[0]);
        Assert.Same(positions[0], page.Before);
        Assert.Same(positions[2], page.After);
        Assert.Equal(83, page.TotalCount);
    }
}
