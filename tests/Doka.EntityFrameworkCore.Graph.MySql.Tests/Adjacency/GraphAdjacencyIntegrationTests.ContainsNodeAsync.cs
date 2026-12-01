namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyIntegrationTests
{
    /// <summary>Population and reflexive results require no derived state or write-on-read activation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ContainsNodeAsync_NodeOnlyQueries_DoNotRequireOrReadAdjacencyCoverage(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            "native",
            false,
            cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<MaintenanceFixture.SimpleGraph>()
            .InGraph(7L)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var present = await graph.ContainsNodeAsync("isolate", cancellationToken);
        var reflexive = await graph.CanReachAsync("isolate", "isolate", cancellationToken);
        var commands = database.Probe.Commands;

        // Assert
        Assert.True(present);
        Assert.True(reflexive);
        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains("Maint_Scope", StringComparison.Ordinal)
                || command.Sql.Contains("Maint_Generation", StringComparison.Ordinal)
                || command.Sql.Contains("Maint_SimpleArc", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
