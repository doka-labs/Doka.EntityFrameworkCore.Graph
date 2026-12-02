namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationBindingTests
{
    [Fact]
    public async Task AddEdgeAsync_SimpleDataExtension_UsesTheSameTypedAddressedTerminal()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(MutationForwardingFixture.ConfigureData);
        var writer = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations();

        var input = new EdgeInput<long>(7, 8);
        var values = new MutationProbeValues();

        // Act
        var receipt = await writer
            .WithData(MutationForwardingFixture.Probe)
            .AddEdgeAsync(input, values, TestContext.Current.CancellationToken);

        // Assert
        var request = Assert.IsType<GraphEdgeDataAddRequest<Guid, long, SimpleEdgeKey<long>, MutationProbeValues>>(
            fixture.Executor.LastRequest);

        Assert.Same(input, request.Operation.Structure);
        Assert.Same(values, request.Values);
        Assert.Equal(0, values.Reads);
        Assert.Equal(new SimpleEdgeKey<long>(7, 8, EdgeKind.Directed), receipt.Edge.Key);
        Assert.Equal(1, fixture.Executor.Calls);
    }
}
