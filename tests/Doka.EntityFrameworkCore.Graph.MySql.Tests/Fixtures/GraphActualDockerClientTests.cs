using Doka.Graph.Testing.Containers;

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
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);

        // Act
        var timeout = GraphDockerClientObservation.ReadSingleClientTimeout();

        // Assert
        Assert.Equal(Timeout.InfiniteTimeSpan, timeout);
    }
}
