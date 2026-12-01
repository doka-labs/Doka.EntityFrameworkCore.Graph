namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyIntegrationTests
{
    /// <summary>Rebuilt coverage serves actual public paths through arc SQL, preserving original admission.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ReadAsync_PublicPairAndPathReads_ConsumeActiveArcsAndPreserveAdmission(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            layout,
            named,
            cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        if (named)
        {
            await context
                .Graph<MaintenanceFixture.NamedGraph>()
                .InGraph(7L)
                .RebuildAsync(cancellationToken);
        }
        else
        {
            await context
                .Graph<MaintenanceFixture.SimpleGraph>()
                .InGraph(7L)
                .RebuildAsync(cancellationToken);
        }

        using var observation = database.Probe.Observe();

        // Act
        var result = named
            ? await ReadAsync(
                context
                    .Graph<MaintenanceFixture.NamedGraph>()
                    .InGraph(7L)
                    .Structural(),
                cancellationToken)
            : await ReadAsync(
                context
                    .Graph<MaintenanceFixture.SimpleGraph>()
                    .InGraph(7L)
                    .Structural(),
                cancellationToken);

        var commands = database.Probe.Commands;
        var coverageCommands = commands
            .Where(command => command.Sql.Contains(
                "Maint_Scope",
                StringComparison.Ordinal))
            .ToArray();

        // Assert
        Assert.True(result.Forward);
        Assert.True(result.Backward);
        Assert.False(result.Blocked);
        Assert.False(result.Disconnected);
        Assert.Equal(1, result.PathEdges);
        Assert.Contains(
            commands,
            command => command.Sql.Contains(
                named
                    ? "Maint_MultiArc"
                    : "Maint_SimpleArc",
                StringComparison.Ordinal));

        Assert.Equal(5, coverageCommands.Length);
        Assert.All(
            coverageCommands,
            command => Assert.Contains(
                "Maint_Generation",
                command.Sql,
                StringComparison.Ordinal));

        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains("FOR UPDATE", StringComparison.Ordinal)
                || command.Sql.Contains("LOCK IN SHARE MODE", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
