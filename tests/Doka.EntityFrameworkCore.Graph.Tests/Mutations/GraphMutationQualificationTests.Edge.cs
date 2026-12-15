namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationQualificationTests
{
    [Theory]
    [InlineData(GraphEdgeMutationOperation.Remove)]
    [InlineData(GraphEdgeMutationOperation.RemoveUsingHost)]
    public void Edge_DescriptionAndInquiry_NeverExecuteADeclaredKeyComparisonCallback(
        GraphEdgeMutationOperation operation
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(ConfigureCountingComparison);
        var source = fixture
            .Context
            .Graph<CountingReferenceGraph>()
            .InGraph("alpha");

        var consumer = fixture
            .Context
            .Graph<CountingReferenceGraph>()
            .InGraph("ALPHA");

        var key = new SimpleEdgeKey<long>(1, 2, EdgeKind.Directed);
        var reference = new EdgeReference<string, long, SimpleEdgeKey<long>>(
            source.Reference,
            key,
            1,
            2,
            EdgeKind.Directed);

        CountingReferenceGraph.Comparisons = 0;

        // Act
        var description = consumer
            .Mutations()
            .Edge(reference);

        var support = description.InspectSupport(operation);

        // Assert
        Assert.Equal(GraphSupportStatus.Supported, support.Status);
        Assert.Equal(0, CountingReferenceGraph.Comparisons);
        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
