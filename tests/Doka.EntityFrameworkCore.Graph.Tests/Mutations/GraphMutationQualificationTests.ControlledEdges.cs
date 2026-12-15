namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationQualificationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_PreCanceledSingleEdge_PreservesTheTokenWithoutStartingTheGroup(
        bool add
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        var capture = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .WithDirectChanges();

        // Act
        var failure = await Record.ExceptionAsync(() => add
            ? capture.AddEdgeAsync(1L, 2L, static (_, _) => Task.CompletedTask, cancellation.Token)
            : capture.RemoveEdgeAsync(1L, 2L, static (_, _) => Task.CompletedTask, cancellation.Token));

        // Assert
        Assert.Equal(
            cancellation.Token,
            Assert.IsAssignableFrom<OperationCanceledException>(failure)
                .CancellationToken);

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
