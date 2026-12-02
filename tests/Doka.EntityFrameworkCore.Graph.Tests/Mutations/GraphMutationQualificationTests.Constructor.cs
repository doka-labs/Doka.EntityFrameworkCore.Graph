namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationQualificationTests
{
    [Theory]
    [InlineData("add")]
    [InlineData("remove")]
    public void Constructor_UnknownReceiptOutcomes_CannotBePublishedAsSuccessfulOperationFacts(
        string receipt
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var graph = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Reference;

        var key = new SimpleEdgeKey<long>(1, 2, EdgeKind.Directed);
        var edge = new EdgeReference<Guid, long, SimpleEdgeKey<long>>(graph, key, 1, 2, EdgeKind.Directed);

        // Act
        var error = Record.Exception(() =>
        {
            if (receipt is "add")
            {
                _ = new GraphEdgeAddReceipt<Guid, long, SimpleEdgeKey<long>>((GraphAddOutcome)99, edge);
            }
            else
            {
                _ = new GraphEdgeRemoveReceipt<Guid, long, SimpleEdgeKey<long>>((GraphRemoveOutcome)99, key);
            }
        });

        // Assert
        Assert.Equal(
            "outcome",
            Assert.IsType<ArgumentOutOfRangeException>(error)
                .ParamName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(99)]
    public void Constructor_UnknownMutationRejectionReasons_DoNotEnterTheCommonErrorCatalog(
        int reason
    )
    {
        // Arrange
        var invalid = (GraphMutationRejectionReason)reason;

        // Act
        var error = Record.Exception(() => new GraphMutationRejectedException(invalid, "Invalid reason."));

        // Assert
        Assert.Equal(
            "reason",
            Assert.IsType<ArgumentOutOfRangeException>(error)
                .ParamName);
    }
}
