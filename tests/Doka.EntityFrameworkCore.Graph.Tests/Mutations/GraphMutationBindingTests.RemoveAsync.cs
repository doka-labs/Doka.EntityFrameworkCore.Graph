namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationBindingTests
{
    [Fact]
    public async Task RemoveAsync_DeliberatelyExtractedForeignKey_IsALocalAddressWithoutRecoveredProvenance()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var scope = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var relative = new EdgeReference<Guid, long, SimpleEdgeKey<long>>(
            new GraphReference<Guid>(Guid.NewGuid()),
            new SimpleEdgeKey<long>(8, 9, EdgeKind.Directed),
            8,
            9,
            EdgeKind.Directed);

        // Act
        var receipt = await scope
            .Mutations()
            .Edge(relative.Key)
            .RemoveAsync(TestContext.Current.CancellationToken);

        // Assert
        var request = Assert.IsType<GraphEdgeRemoveRequest<Guid, long, SimpleEdgeKey<long>>>(
            fixture.Executor.LastRequest);

        Assert.False(request.ReferenceOperand.IsSpecified);
        Assert.Equal(relative.Key, receipt.Key);
        Assert.Equal(GraphRemoveOutcome.AlreadyAbsent, receipt.Outcome);
        Assert.Equal(1, fixture.Executor.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemoveAsync_CommonForwarding_DoesNotWrapProviderOrCancellationFailures(
        bool canceled
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var expected = canceled
            ? (Exception)new OperationCanceledException(cancellation.Token)
            : new DataException("Native producer fault.");

        fixture.Executor.Failure = expected;
        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(1, 2);

        // Act
        var error = await Record.ExceptionAsync(() => edge.RemoveAsync(cancellation.Token));

        // Assert
        Assert.Same(expected, error);
        Assert.Equal(cancellation.Token, fixture.Executor.LastToken);
        Assert.Null(GraphFailures.Inspect(expected));
        Assert.Equal(1, fixture.Executor.Calls);
    }
}
