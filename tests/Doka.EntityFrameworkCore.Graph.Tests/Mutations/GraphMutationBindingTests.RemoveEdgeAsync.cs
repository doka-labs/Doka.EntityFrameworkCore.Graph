namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationBindingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemoveEdgeAsync_SimpleComfortTerminals_ForwardOneRequestTokenAndOrdinaryReceipt(
        bool remove
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var scope = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        object receipt = remove
            ? await scope.RemoveEdgeAsync(11, 22, cancellationToken)
            : await scope.AddEdgeAsync(11, 22, cancellationToken);

        // Assert
        if (remove)
        {
            var result = Assert.IsType<GraphEdgeRemoveReceipt<Guid, long, SimpleEdgeKey<long>>>(receipt);
            Assert.Equal(GraphRemoveOutcome.AlreadyAbsent, result.Outcome);
            Assert.Equal(new SimpleEdgeKey<long>(11, 22, EdgeKind.Directed), result.Key);
            Assert.IsType<GraphEdgeRemoveRequest<Guid, long, SimpleEdgeKey<long>>>(fixture.Executor.LastRequest);
        }
        else
        {
            var result = Assert.IsType<GraphEdgeAddReceipt<Guid, long, SimpleEdgeKey<long>>>(receipt);
            Assert.Equal(GraphAddOutcome.AlreadyPresent, result.Outcome);
            Assert.Equal(scope.Reference, result.Edge.Graph);
            Assert.Equal(11, result.Edge.Source);
            Assert.Equal(22, result.Edge.Target);
            Assert.Equal(EdgeKind.Directed, result.Edge.Kind);
            Assert.IsType<GraphEdgeAddRequest<Guid, long, SimpleEdgeKey<long>>>(fixture.Executor.LastRequest);
        }

        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(cancellationToken, fixture.Executor.LastToken);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
