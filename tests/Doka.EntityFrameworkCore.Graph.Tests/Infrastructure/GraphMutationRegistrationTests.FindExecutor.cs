namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationRegistrationTests
{
    [Fact]
    public async Task FindExecutor_MatchingExternalEfScope_ResolvesTheSameActualScopedForwardingInstance()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var scope = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty);

        var binding = scope.Mutations()
            .Binding;

        var actual = fixture.Context.GetService<GraphMutationExecutor>();

        // Act
        var resolved = binding.FindExecutor();
        var receipt = await scope.RemoveEdgeAsync(1, 2, TestContext.Current.CancellationToken);

        // Assert
        Assert.Same(actual, resolved);
        Assert.Same(fixture.Executor, resolved);
        Assert.Equal(GraphRemoveOutcome.AlreadyAbsent, receipt.Outcome);
        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
