namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyRebuildTests
{
    /// <summary>Current scalar pages preserve real server-side payload filters without returning the payload.</summary>
    [Theory]
    [MemberData(nameof(CompactNodeLayouts))]
    public async Task
        RebuildAndValidateAsync_CurrentSourceProjection_KeepsFilterColumnsAvailableOnlyInsideTheNativeRoot(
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

        var columns = new CurrentSourceColumns();
        await using var context = database.CreateContext(interceptor: columns);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
            VALUES (UNHEX('EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE'), 7, 'filtered', 1, 'exclude')
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var valid = named
            ? await RebuildAndValidateAsync(
                context
                    .Graph<MaintenanceFixture.NamedGraph>()
                    .InGraph(7L),
                cancellationToken)
            : await RebuildAndValidateAsync(
                context
                    .Graph<MaintenanceFixture.SimpleGraph>()
                    .InGraph(7L),
                cancellationToken);

        var binding = GraphBinding.Create(
            context,
            named
                ? typeof(MaintenanceFixture.NamedGraph)
                : typeof(MaintenanceFixture.SimpleGraph));

        var role = binding.Descriptor.Adjacency!.Tables.Single(role =>
            role.Role is GraphAdjacencyTableRole.CompactNode);

        var metadata = context.Model.FindEntityType(role.EntityName)
            ?? throw new InvalidOperationException("The projected-source fixture lost its selected compact-node role.");

        var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());
        var mappings = await MaintenanceFixture.ScalarAsync(
            context,
            $$"""SELECT COUNT(*) FROM {{table.Address}} WHERE `S0` = 7 AND `Generation` = 1""",
            cancellationToken);

        var surviving = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintNodes` WHERE `GraphId` = 7",
            cancellationToken);

        // Assert
        Assert.True(valid);
        Assert.Equal(4L, mappings);
        Assert.Equal(5L, surviving);
        Assert.NotEmpty(columns.Returned);
        Assert.All(columns.Returned, fields => Assert.DoesNotContain("Payload", fields));
        Assert.All(columns.Sql, sql => Assert.Contains("`Payload`", sql, StringComparison.Ordinal));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
