namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetPopulationTests
{
    /// <summary>Checks that a partial last page and a full page use one insert per role each.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RebuildOnlineAsync_TwoPages_InsertsOneSetPerRoleAndPage(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model, false);
                model.HasGraph<GraphScalabilityAccess>(graph => graph.Adjacency(storage => storage
                    .ToTables("ScaleAdj")
                    .EnableOnlineRebuild()));
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var caller = database.CreateContext();
        await caller.Database.OpenConnectionAsync(cancellationToken);
        await GraphScalabilityWorkload.SeedAsync(caller, 65, false, cancellationToken);
        var maintenance = caller
            .Graph<GraphScalabilityAccess>()
            .InGraph(1L)
            .Structural()
            .Maintenance();

        await using (var transaction = await caller.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken))
        {
            await maintenance.RebuildAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        var initialCommands = database.Probe.Commands.Count;

        // Act
        var result = await maintenance.RebuildOnlineAsync(
            async (phase, phaseCancellationToken) =>
            {
                await using var host = database.CreateContext();
                await using var transaction = await host.Database.BeginTransactionAsync(
                    phase.RequiredIsolation,
                    phaseCancellationToken);

                await phase.ExecuteAsync(
                    host
                        .Graph<GraphScalabilityAccess>()
                        .InGraph(1L)
                        .Structural(),
                    phaseCancellationToken);

                await transaction.CommitAsync(phaseCancellationToken);
            },
            cancellationToken);

        // Assert
        Assert.Equal(GraphRebuildMode.Online, result.Mode);
        Assert.Equal(
            2,
            database
                .Probe
                .Commands
                .Skip(initialCommands)
                .Count(command => command.Sql.StartsWith(
                    "INSERT INTO `ScaleAdjMultiOwner`",
                    StringComparison.Ordinal)));

        Assert.Equal(
            2,
            database
                .Probe
                .Commands
                .Skip(initialCommands)
                .Count(command => command.Sql.StartsWith("INSERT INTO `ScaleAdjMultiArc`", StringComparison.Ordinal)));
    }
}
