namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationBindingTests
{
    [Fact]
    public void Dispose_Receipts_AreImmutableValuesThatRemainUsableAfterContextDisposal()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var scope = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var key = new SimpleEdgeKey<long>(3, 4, EdgeKind.Directed);
        var edge = new EdgeReference<Guid, long, SimpleEdgeKey<long>>(scope.Reference, key, 3, 4, EdgeKind.Directed);

        // Act
        var added = new GraphEdgeAddReceipt<Guid, long, SimpleEdgeKey<long>>(GraphAddOutcome.Added, edge);
        var removed = new GraphEdgeRemoveReceipt<Guid, long, SimpleEdgeKey<long>>(GraphRemoveOutcome.Removed, key);
        fixture.Context.Dispose();
        var error = Record.Exception(added.Edge.EnsureValid);

        // Assert
        Assert.Null(error);
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(key, removed.Key);
        Assert.All(
            added
                .GetType()
                .GetProperties(),
            property => Assert.Null(property.SetMethod));

        Assert.All(
            removed
                .GetType()
                .GetProperties(),
            property => Assert.Null(property.SetMethod));
    }
}
