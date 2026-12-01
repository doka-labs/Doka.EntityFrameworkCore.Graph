namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphSetCompositionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Constructor_OrientedStepConstructor_RejectsAnInvalidOriginalEdge(
        bool reversed
    )
    {
        // Arrange
        var edge = default(EdgeReference<int, string, int>);

        // Act
        var failure = Record.Exception(() =>
        {
            _ = new GraphStep<int, string, int>(edge, reversed);
        });

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }
}
