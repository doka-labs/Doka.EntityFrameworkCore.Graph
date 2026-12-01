namespace Doka.Graph.Tests;

public sealed partial class GraphReadOwnershipTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task CanReachAsync_HostHardTransitionLimit_ConstrainsAGenerousExactCall(
        long hardLimit
    )
    {
        // Arrange
        var source = GraphTraversalTests.Chain();
        var traversal = new GraphTraversal<string, int, int>(
            source,
            hardLimits: new GraphQueryOptions { MaxExaminedTransitions = hardLimit });

        var call = new GraphQueryOptions { MaxExaminedTransitions = 100 };

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await traversal.CanReachAsync(
                0,
                2,
                options: call,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(hardLimit, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LiveCursors);
    }

    [Fact]
    public async Task CanReachAsync_OmittedCallLimit_ConsumesTheConfiguredHostDefault()
    {
        // Arrange
        var source = GraphTraversalTests.Chain();
        var traversal = new GraphTraversal<string, int, int>(
            source,
            defaults: new GraphQueryOptions { MaxExaminedTransitions = 1 });

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await traversal.CanReachAsync(
                0,
                2,
                direction: GraphTraversalDirection.Forward,
                options: null,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
    }

    [Fact]
    public async Task CanReachAsync_ExplicitCallLimit_ReplacesAHostDefaultWhenNoHardLimitConstrainsIt()
    {
        // Arrange
        var source = GraphTraversalTests.Chain();
        var traversal = new GraphTraversal<string, int, int>(
            source,
            defaults: new GraphQueryOptions { MaxExaminedTransitions = 0 });

        var call = new GraphQueryOptions { MaxExaminedTransitions = 100 };

        // Act
        var reachable = await traversal.CanReachAsync(
            0,
            2,
            options: call,
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(reachable);
        Assert.Equal(2, source.LastExecution!.ExaminedTransitions);
    }
}
