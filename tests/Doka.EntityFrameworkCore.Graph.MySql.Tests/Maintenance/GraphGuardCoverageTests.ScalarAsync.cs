namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    /// <summary>
    /// Ordinary resolver literals must retain the same native case and accent comparison as mapped atoms.
    /// </summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ScalarAsync_UnicodeLiteralEndpointAliases_AreComparedByTheNativeResolver(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureUnicodeLiteralGraph,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "SET collation_connection = 'utf8mb4_unicode_ci'",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `MaintGraphs` (`Id`) VALUES (7)",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
            VALUES (UNHEX('11111111111111111111111111111111'), 7, 'first', 1, 'ok'),
            (UNHEX('22222222222222222222222222222222'), 7, 'second', 1, 'ok')
            """,
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `MaintOriginals` (`StorageId`, `GraphId`, `From`, `To`, `Kind`, `Enabled`)
            VALUES (UNHEX('AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA'), 7, 'first', 'second', 'D', 1)
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var graph = context
            .Graph<UnicodeLiteralGraph>()
            .InGraph(7L);

        var request = graph.CreateRequest(
            GraphStructuralOperation.ContainsNode,
            new UnicodeNodeKey("RESUME", "first"),
            default!,
            false);

        var identity = new MySqlGraphIdentityResolution<long, UnicodeNodeKey, Guid>(request);
        var source = request.Binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        var root = identity.Root(source);
        var row = Expression.Parameter(root.ElementType, "original");
        var from = identity.Endpoint(source.SourceKey!, row);
        var to = identity.Endpoint(source.TargetKey!, row);
        var query = MySqlGraphSourceQuery.Select<bool[]>(
            root,
            Expression.Lambda(
                Expression.NewArrayInit(typeof(bool), from.Exists, to.Exists),
                row));

        using var observation = database.Probe.Observe();

        // Act
        var native = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT (CONVERT(0x52C3A973756DC3A9 USING utf8mb4) <=> 'RESUME')",
            cancellationToken);

        var endpoints = await query.ToListAsync(cancellationToken);
        var inspection = await graph
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.Structure,
                },
                cancellationToken);

        // Assert
        Assert.Equal(1L, native);
        Assert.Equal([true, true], Assert.Single(endpoints));
        Assert.True(inspection.IsValid);
        Assert.Equal(GraphValidationAreas.Structure, inspection.ValidatedAreas);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Overlapping participation aliases keep the one actual endpoint principal.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ScalarAsync_OverlappingNodeAliases_PreserveOneActualNativeEndpointClaim(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAliasDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var graph = context
            .Graph<AliasGraph>()
            .InGraph(7L);

        var query = AliasClaimQuery(context);

        using var observation = database.Probe.Observe();

        // Act
        var native = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `MaintNodes` WHERE `GraphId` = 7 AND `Id` = 'first'",
            cancellationToken);

        var exists = await graph.ContainsNodeAsync("first", cancellationToken);
        var claims = await query.ToListAsync(cancellationToken);
        var inspection = await graph
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.Structure,
                },
                cancellationToken);

        // Assert
        Assert.Equal(1L, native);
        Assert.True(exists);
        Assert.Equal([1, 1], Assert.Single(claims));
        Assert.True(inspection.IsValid);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
