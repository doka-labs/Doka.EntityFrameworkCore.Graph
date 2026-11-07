using Doka.Graph.Testing.Containers;
using DockerClientCache =
    System.Collections.Concurrent.ConcurrentDictionary<System.Uri, System.Lazy<Docker.DotNet.IDockerClient>>;

namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks the actual native fixture's cached client after real container startup.</summary>
public sealed class GraphActualDockerClientTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses the same server owner as ordinary native Graph cases.</summary>
    public GraphActualDockerClientTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>The real container lifecycle uses an unbounded request client, not only an isolated adapter.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task StartedFixtureUsesTheConfiguredCachedDockerClient(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, token);
        var endpoint = GraphContainerPolicy.DockerEndpoint.Endpoint;

        // Act
        // WHY: The pinned dependency has no public cached-client accessor. This test only reads it;
        // production configuration never reflects over, clears or replaces that private cache.
        var clientType = typeof(ContainerBuilder).Assembly
            .GetType("DotNet.Testcontainers.Clients.DockerApiClient", throwOnError: true)!;

        var field = clientType.GetField("Clients", BindingFlags.NonPublic | BindingFlags.Static);
        var clients = Assert.IsType<DockerClientCache>(field?.GetValue(null));
        var present = clients.TryGetValue(endpoint, out var actual);

        // Assert
        Assert.True(present);
        Assert.NotNull(actual);
        Assert.True(actual.IsValueCreated);
        Assert.Equal(Timeout.InfiniteTimeSpan, actual.Value.Options.Timeout);
        Assert.Equal(endpoint, actual.Value.Options.Endpoint);
    }
}
