namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationQualificationTests
{
    [Fact]
    public async Task AddNamedEdgeAsync_IndependentlyNamedAddition_IsNotAnAnonymousSimpleEdgeShortcut()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var writer = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations();

        // Act
        var error = await Record.ExceptionAsync(() => writer.AddNamedEdgeAsync(
            new SimpleEdgeKey<long>(1, 2, EdgeKind.Directed),
            new EdgeInput<long>(1, 2),
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
