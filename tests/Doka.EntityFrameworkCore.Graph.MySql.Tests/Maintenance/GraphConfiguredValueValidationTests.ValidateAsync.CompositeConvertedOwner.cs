namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphConfiguredValueValidationTests
{
    /// <summary>Native complete tuple ownership keeps converted CI atoms, scope and participation together.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ValidateAsync_CompositeConvertedOwner_UsesAllNativeCoordinatesAndTheActualParentFilter(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureCompositeOwner,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            """INSERT INTO `CompositeValueScopes` (`Tenant`, `Graph`) VALUES (11, 7), (99, 7)""",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `CompositeValueNodes` (`Id`, `Tenant`, `Graph`)
            VALUES (1, 11, 7), (2, 11, 7), (3, 99, 7), (4, 99, 7)
            """,
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `CompositeValueEdges` (`Storage`, `Tenant`, `Graph`, `Class`, `Code`, `From`, `To`,
            `Enabled`)
            VALUES (1, 11, 7, 1, 'EDGE', 1, 2, 1), (2, 11, 7, 2, 'EDGE', 1, 2, 0), (3, 99, 7, 1, 'EDGE', 3,
            4, 1)
            """,
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `CompositeValueWindows` (`Id`, `Tenant`, `Graph`, `Class`, `Code`, `Start`, `End`)
            VALUES (1, 11, 7, 1, 'edge', '2026-01-01 01:00:00', '2026-01-01 03:00:00'), (2, 11, 7, 2,
            'edge', '2026-01-01 01:00:00', '2026-01-01 03:00:00'), (3, 99, 7, 1, 'edge',
            '2026-01-01 01:00:00', '2026-01-01 03:00:00')
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var report = await context
            .Graph<CompositeValueGraph>()
            .InGraph(new ValueScopeKey(11, 7))
            .Structural()
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions { Areas = GraphValidationAreas.ConfiguredValues },
                cancellationToken);

        // Assert
        Assert.False(report.IsValid);
        Assert.Equal(1L, report.TotalFindingCount.Value);
        var targetIssue = Assert.IsType<GraphIssueTarget<ValueScopeKey, int, ValueCompositeEdgeKey>.Edge>(
            Assert.Single(report.Findings)
                .Target);

        Assert.Equal(new ValueCompositeEdgeKey(1, new ValueCode("EDGE")), targetIssue.Reference.Key);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
