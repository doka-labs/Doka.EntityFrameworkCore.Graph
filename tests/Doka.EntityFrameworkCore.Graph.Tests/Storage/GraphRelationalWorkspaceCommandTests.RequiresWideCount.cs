namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRelationalWorkspaceCommandTests
{
    /// <summary>Chooses the extra native proof only when the declared change can exceed Int32 cardinality.</summary>
    [Theory]
    [InlineData(0L, false)]
    [InlineData(2147483647L, false)]
    [InlineData(2147483648L, true)]
    [InlineData(long.MaxValue, true)]
    public void RequiresWideCount_WideCountSelection_PreservesTheExactInt32Boundary(
        long maximum,
        bool expected
    )
    {
        // Arrange
        var bound = maximum;

        // Act
        var wide = GraphRelationalWorkspaceCommand.RequiresWideCount(bound);

        // Assert
        Assert.Equal(expected, wide);
    }
}
