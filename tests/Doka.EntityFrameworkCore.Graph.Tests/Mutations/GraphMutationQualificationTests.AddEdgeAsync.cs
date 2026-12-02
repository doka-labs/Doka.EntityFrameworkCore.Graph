namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationQualificationTests
{
    [Fact]
    public async Task AddEdgeAsync_AMixedDefinition_RequiresExplicitStructuralIntentBeforeExecution()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(ConfigureMixed);
        var writer = fixture
            .Context
            .Graph<MixedGraph>()
            .InGraph(Guid.Empty)
            .Mutations();

        // Act
        var error = await Record.ExceptionAsync(() => writer.AddEdgeAsync(
            new EdgeInput<long>(1, 2),
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            "structure",
            Assert.IsType<ArgumentException>(error)
                .ParamName);

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(EdgeKind.Directed)]
    [InlineData(EdgeKind.Undirected)]
    public async Task AddEdgeAsync_ExplicitMixedKindAndOriginalEndpointOrder_ReachTheSameTypedTerminal(
        EdgeKind kind
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(ConfigureMixed);
        var writer = fixture
            .Context
            .Graph<MixedGraph>()
            .InGraph(Guid.Empty)
            .Mutations();

        var structure = new EdgeInput<long>(22, 11, kind);

        // Act
        var receipt = await writer.AddEdgeAsync(structure, TestContext.Current.CancellationToken);

        // Assert
        var request = Assert.IsType<GraphEdgeAddRequest<Guid, long, SimpleEdgeKey<long>>>(fixture.Executor.LastRequest);

        Assert.Same(structure, request.Structure);
        Assert.Equal(22, request.Key.First);
        Assert.Equal(11, request.Key.Second);
        Assert.Equal(kind, request.Key.Kind);
        Assert.Equal(request.Key, receipt.Edge.Key);
        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
