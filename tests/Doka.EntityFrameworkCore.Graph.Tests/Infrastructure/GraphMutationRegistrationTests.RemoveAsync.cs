namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationRegistrationTests
{
    [Theory]
    [InlineData("missing")]
    [InlineData("additional")]
    [InlineData("foreign")]
    [InlineData("provider")]
    public async Task RemoveAsync_ExternalEfScope_ChangesAreCheckedAtTheActualTerminal(
        string kind
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(
            registerExecutor: kind is not "missing",
            configureServices: services =>
            {
                if (kind is "foreign")
                {
                    for (var index = services.Count - 1; index >= 0; index--)
                    {
                        if (!services[index].IsKeyedService
                            && services[index].ServiceType == typeof(GraphMutationExecutor))
                        {
                            services.RemoveAt(index);
                        }
                    }
                }

                if (kind is "foreign" or "additional")
                {
                    services.AddScoped<GraphMutationExecutor, GenericExecutor<int>>();
                }
            });

        if (kind is "provider")
        {
            fixture.Executor.NativeProviderName = "Another.Provider";
        }

        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(1, 2);

        // Act
        var error = await Record.ExceptionAsync(() => edge.RemoveAsync(TestContext.Current.CancellationToken));

        // Assert
        if (kind is "missing" or "provider")
        {
            Assert.Equal(
                kind is "missing"
                    ? GraphQueryFailureReason.MissingExecutor
                    : GraphQueryFailureReason.ProviderMismatch,
                Assert.IsType<GraphQueryException>(error)
                    .Reason);
        }
        else
        {
            Assert.Contains(
                "exactly one native executor",
                Assert.IsType<InvalidOperationException>(error)
                    .Message,
                StringComparison.Ordinal);
        }

        Assert.All(fixture.Executors.OfType<MutationForwardingExecutor>(), executor => Assert.Equal(0, executor.Calls));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
