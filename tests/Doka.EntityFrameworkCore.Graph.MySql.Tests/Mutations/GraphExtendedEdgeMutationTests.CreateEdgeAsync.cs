namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphExtendedEdgeMutationTests
{
    /// <summary>Returns independent native generated originals even when all endpoints are identical.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateEdgeAsync_GeneratedEdges_ReturnExactNativeIdentities(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations()
            .WithData(s_data);

        using var observation = database.Probe.Observe();

        // Act
        var first = await writer.CreateEdgeAsync(new EdgeInput<long>(1, 2), new Values("first", 11), cancellationToken);
        var second = await writer.CreateEdgeAsync(
            new EdgeInput<long>(1, 2),
            new Values("second", 22),
            cancellationToken);

        var actual = await host
            .Set<ExtendedEdge>()
            .OrderBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                row.Payload,
                row.Amount,
            })
            .ToListAsync(cancellationToken);

        // Assert
        Assert.NotEqual(first.Key, second.Key);
        Assert.Equal(new[] { first.Key, second.Key }, actual.Select(row => row.Id));
        Assert.Equal(s_expectedStringFirstSecond, actual.Select(row => row.Payload));
        Assert.Equal(new long[] { 11, 22 }, actual.Select(row => row.Amount));
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Attributes the original despite a stale session identity and a trigger's generated insert.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateEdgeAsync_GeneratedIdentity_IsNotTakenFromAStaleSessionOrTriggerInsert(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE `GeneratedAudit` (`Id` BIGINT NOT NULL AUTO_INCREMENT,`OriginalId` BIGINT NOT NULL,
            PRIMARY KEY (`Id`)) ENGINE=InnoDB AUTO_INCREMENT=900
            """,
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            """
            CREATE TRIGGER `GeneratedAuditAfterInsert` AFTER INSERT ON `ExtendedEdges` FOR EACH ROW INSERT
            INTO `GeneratedAudit` (`OriginalId`) VALUES (NEW.`Id`)
            """,
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync("DO LAST_INSERT_ID(777)", cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations()
            .WithData(s_data);

        using var observed = database.Probe.Observe();

        // Act
        var created = await writer.CreateEdgeAsync(
            new EdgeInput<long>(1, 2),
            new Values("generated", 11),
            cancellationToken);

        var actual = await host
            .Set<ExtendedEdge>()
            .Select(row => row.Id)
            .SingleAsync(cancellationToken);

        var audit = await host
            .Database
            .SqlQueryRaw<long>("SELECT `OriginalId` AS `Value` FROM `GeneratedAudit`")
            .SingleAsync(cancellationToken);

        var auditId = await host
            .Database
            .SqlQueryRaw<long>("SELECT `Id` AS `Value` FROM `GeneratedAudit`")
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(actual, created.Key);
        Assert.Equal(actual, audit);
        Assert.Equal(900, auditId);
        Assert.NotEqual(777, actual);
        Assert.NotEqual(auditId, actual);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Publishes a server-default string key independently of the returned physical identity.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateEdgeAsync_GeneratedServer_DefaultKeyComesFromTheExactReturnedOriginal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<DefaultKeyGraph>()
            .InGraph(7L)
            .Mutations();

        // Act
        var first = await writer.CreateEdgeAsync(new EdgeInput<long>(1L, 2L), cancellationToken);
        var second = await writer.CreateEdgeAsync(new EdgeInput<long>(1L, 2L), cancellationToken);
        var stored = await host
            .Set<ExtendedEdge>()
            .OrderBy(row => row.Id)
            .Select(row => row.Token)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new[] { first.Key, second.Key }, stored);
        Assert.NotEqual(first.Key, second.Key);
        Assert.All(stored, value => Assert.True(Guid.TryParse(value, out _)));
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
