namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationQualificationTests
{
    [Theory]
    [InlineData("relative")]
    [InlineData("instance")]
    [InlineData("definition")]
    [InlineData("store")]
    public async Task ExecuteRemoveAsync_AnAdversarialReferenceRequest_IsCheckedAgainEvenForAnAlreadyAbsentCore(
        string mismatch
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(ConfigureForeignDefinition);
        var context = fixture.Context;
        var scope = context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var key = new SimpleEdgeKey<long>(1, 2, EdgeKind.Directed);
        var foreignGraph = mismatch switch
        {
            "relative" => new GraphReference<Guid>(Guid.Empty),
            "instance" => context
                .Graph<BasicGraph>()
                .InGraph(Guid.NewGuid())
                .Reference,
            "definition" => context
                .Graph<ForeignMutationGraph>()
                .InGraph(Guid.Empty)
                .Reference,
            _ => OtherStoreReference(context),
        };

        var reference = new EdgeReference<Guid, long, SimpleEdgeKey<long>>(foreignGraph, key, 1, 2, EdgeKind.Directed);
        var request = new GraphEdgeRemoveRequest<Guid, long, SimpleEdgeKey<long>>(
            scope.Mutations()
                .Binding,
            key,
            GraphValue.Specified(reference));

        // Act
        var error = await Record.ExceptionAsync(() => fixture.Executor.ExecuteRemoveAsync(
            request,
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            "reference",
            Assert.IsType<ArgumentException>(error)
                .ParamName);

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("node")]
    [InlineData("edge")]
    public async Task ExecuteRemoveAsync_AForgedInternalRequest_CannotBypassTheDefinitionKeyTypes(
        string mismatch
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var binding = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Binding;

        // Act
        var error = await Record.ExceptionAsync(() => mismatch is "node"
            ? fixture.Executor.ExecuteRemoveAsync(
                new GraphEdgeRemoveRequest<Guid, string, SimpleEdgeKey<string>>(
                    binding,
                    new SimpleEdgeKey<string>("first", "second", EdgeKind.Directed),
                    default),
                TestContext.Current.CancellationToken)
            : fixture.Executor.ExecuteRemoveAsync(
                new GraphEdgeRemoveRequest<Guid, long, Guid>(
                    binding,
                    Guid.Empty,
                    default),
                TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, fixture.Executor.Calls);
    }
}
