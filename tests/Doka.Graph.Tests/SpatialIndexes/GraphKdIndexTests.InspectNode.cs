namespace Doka.Graph.Tests;

public sealed partial class GraphKdIndexTests
{
    /// <summary>Single-node inspection borrows captured memory without materializing a tree-sized result.</summary>
    [Fact]
    public void InspectNode_SingleNodeInspection_DoesNotRetainAWholeInspectionCollection()
    {
        // Arrange
        var index = Create(1, [Point(1, 1d), Point(2, 2d), Point(3, 3d)]);
        var expected = index
            .Inspect(CancellationToken.None)[1];

        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 0,
                MaxExaminedTransitions = 1,
            },
            CancellationToken.None);

        // Act
        var actual = index.InspectNode(1, execution);

        // Assert
        Assert.Equal(expected.Ordinal, actual.Ordinal);
        Assert.Equal(expected.Node, actual.Node);
        Assert.Equal(expected.Axis, actual.Axis);
        Assert.Equal(expected.Left, actual.Left);
        Assert.Equal(expected.Right, actual.Right);
        Assert.Equal(expected.Coordinates, actual.Coordinates);
        Assert.Equal(0, execution.RetainedRecords);
    }

    /// <summary>Rejects an invalid ordinal before touching the private compact node array.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void InspectNode_SingleNodeInspection_RejectsMissingOrdinals(
        int ordinal
    )
    {
        // Arrange
        var index = Create(1, [Point(1, 1d)]);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), CancellationToken.None);

        // Act
        var failure = Record.Exception(() => index.InspectNode(ordinal, execution));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(failure);
    }
}
