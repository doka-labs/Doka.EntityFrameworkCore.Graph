namespace Doka.Graph.Tests;

public sealed partial class GraphKdIndexTests
{
    [Fact]
    public void Create_DuplicateNodeIdentity_IsRejected()
    {
        // Arrange
        GraphKdPoint<int, int>[] points = [Point(1, 1), Point(1, 2)];

        // Act
        var failure = Record.Exception(() => Create(1, points));

        // Assert
        Assert.IsType<ArgumentException>(failure);
    }
}
