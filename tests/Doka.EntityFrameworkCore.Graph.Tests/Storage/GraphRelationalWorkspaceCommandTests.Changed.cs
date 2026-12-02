namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRelationalWorkspaceCommandTests
{
    /// <summary>
    /// Retains exact long differences, including a complete drain beyond Int32 and near Int64 maximum.
    /// </summary>
    [Theory]
    [InlineData(2147483648L, 0L, false, 2147483648L)]
    [InlineData(2147483647L, 2147483649L, true, 2L)]
    [InlineData(long.MaxValue - 1, long.MaxValue, true, 1L)]
    [InlineData(long.MaxValue, 0L, false, long.MaxValue)]
    public void Changed_NativeCardinalityDifferences_NeverClampToInt32(
        long before,
        long after,
        bool append,
        long expected
    )
    {
        // Arrange
        var cardinality = new GraphRelationalWorkspaceCardinality("unused", long.MaxValue, before, append);

        // Act
        var changed = cardinality.Changed(before, after);

        // Assert
        Assert.Equal(expected, changed);
    }

    /// <summary>Rejects reversed changes, incomplete drains and impossible tracked/native populations.</summary>
    [Theory]
    [InlineData(3L, 1L, false, 3L, 3L)]
    [InlineData(3L, 2L, true, 3L, 3L)]
    [InlineData(3L, 6L, true, 3L, 2L)]
    [InlineData(2L, 0L, false, 3L, 3L)]
    [InlineData(-1L, 0L, false, -1L, 3L)]
    [InlineData(3L, -1L, true, 3L, 3L)]
    public void Changed_InconsistentCardinality_CannotBePublishedAsSuccess(
        long before,
        long after,
        bool append,
        long tracked,
        long maximum
    )
    {
        // Arrange
        var cardinality = new GraphRelationalWorkspaceCardinality("unused", maximum, tracked, append);

        // Act
        var failure = Record.Exception(() => cardinality.Changed(before, after));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);
    }
}
