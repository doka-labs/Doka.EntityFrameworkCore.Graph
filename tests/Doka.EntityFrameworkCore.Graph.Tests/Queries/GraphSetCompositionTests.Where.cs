namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphSetCompositionTests
{
    [Fact]
    public void Where_OrientedStepMemberExpansion_PreservesTheCoreStepViewsAndOriginalEdge()
    {
        // Arrange
        var graph = new GraphReference<int>(7);
        var rows = new[] { new NativeEdge(1, 2, false), new NativeEdge(1, 2, true) }.AsQueryable();
        var relation = GraphQueryRelation.Create(
            rows,
            row => new GraphStep<int, int, int>(
                new EdgeReference<int, int, int>(graph, 9, row.Source, row.Target, EdgeKind.Undirected),
                row.Reversed));

        // Act
        var actual = relation
            .Where(step => step.From.Key == 2
                && step.To.Key == 1
                && step.Edge.Source == 1
                && step.Edge.Target == 2
                && step.IsReversed)
            .Query
            .ToArray();

        var projected = relation
            .Where(step => step.From.Key == 2)
            .Select(step => new
            {
                From = step.From.Key,
                To = step.To.Key,
                step.Edge.Key,
            })
            .Query
            .ToArray();

        // Assert
        var step = Assert.Single(actual);
        var item = Assert.Single(projected);
        Assert.Equal(step.From.Key, item.From);
        Assert.Equal(step.To.Key, item.To);
        Assert.Equal(step.Edge.Key, item.Key);
        Assert.Equal(1, step.Edge.Source);
        Assert.True(step.IsReversed);
    }
}
