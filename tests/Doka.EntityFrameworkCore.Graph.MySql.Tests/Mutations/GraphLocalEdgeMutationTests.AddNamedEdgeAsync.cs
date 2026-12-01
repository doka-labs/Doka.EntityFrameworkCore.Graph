namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLocalEdgeMutationTests
{
    /// <summary>
    /// Preserves logical zero independently of the generated physical locator and stored orientation.
    /// </summary>
    [Theory]
    [MemberData(nameof(NamedCases))]
    public async Task AddNamedEdgeAsync_PublicNamed_AddPreservesExplicitZeroAndActualMixedStructure(
        string target,
        EdgeKind kind,
        bool self
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureNamed,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<LocalNamedGraph>()
            .InGraph(7L)
            .Mutations();

        var targetKey = self
            ? 1L
            : 2L;

        // Act
        var receipt = await writer.AddNamedEdgeAsync(0L, new EdgeInput<long>(1L, targetKey, kind), cancellationToken);
        var stored = await host
            .Set<LocalOriginal>()
            .AsNoTracking()
            .Select(row => new
            {
                row.StorageId,
                row.LogicalId,
                row.GraphId,
                row.FromId,
                row.ToId,
                row.Kind,
            })
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, receipt.Outcome);
        Assert.Equal(0L, receipt.Edge.Key);
        Assert.Equal(1L, receipt.Edge.Source);
        Assert.Equal(targetKey, receipt.Edge.Target);
        Assert.Equal(kind, receipt.Edge.Kind);
        Assert.True(stored.StorageId > 0L);
        Assert.Equal(0L, stored.LogicalId);
        Assert.Equal(7L, stored.GraphId);
        Assert.Equal(1L, stored.FromId);
        Assert.Equal(targetKey, stored.ToId);
        Assert.Equal(kind, stored.Kind);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>
    /// Accepts the reverse of one existing undirected original while returning its actual orientation.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddNamedEdgeAsync_PublicNamedUndirected_ReverseEnsurePreservesTheStoredOriginalOrientation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureNamed,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """INSERT INTO `LocalOriginals` (`LogicalId`,`GraphId`,`FromId`,`ToId`,`Kind`) VALUES (9,7,1,2,1)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<LocalNamedGraph>()
            .InGraph(7L)
            .Mutations();

        // Act
        var receipt = await writer.AddNamedEdgeAsync(
            9L,
            new EdgeInput<long>(2L, 1L, EdgeKind.Undirected),
            cancellationToken);

        var count = await host
            .Set<LocalOriginal>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.AlreadyPresent, receipt.Outcome);
        Assert.Equal(9L, receipt.Edge.Key);
        Assert.Equal(1L, receipt.Edge.Source);
        Assert.Equal(2L, receipt.Edge.Target);
        Assert.Equal(EdgeKind.Undirected, receipt.Edge.Kind);
        Assert.Equal(1, count);
    }

    /// <summary>Rejects a differing claimed structure of the same named original without changing that row.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddNamedEdgeAsync_PublicNamedConflictingStructure_ReportsIdentityConflict(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureNamed,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """INSERT INTO `LocalOriginals` (`LogicalId`,`GraphId`,`FromId`,`ToId`,`Kind`) VALUES (9,7,1,3,0)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<LocalNamedGraph>()
            .InGraph(7L)
            .Mutations();

        // Act
        var failure = await Record.ExceptionAsync(() => writer.AddNamedEdgeAsync(
            9L,
            new EdgeInput<long>(1L, 2L, EdgeKind.Directed),
            cancellationToken));

        var targetKey = await host
            .Set<LocalOriginal>()
            .Select(row => row.ToId)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.IdentityConflict,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(3L, targetKey);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>
    /// Inserts the discriminator owned by the selected actual EF leaf without constructing Host rows.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddNamedEdgeAsync_PublicTph_AddUsesTheSelectedActualLeafDiscriminator(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureTph,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<LocalTphGraph>()
            .InGraph(7L)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await writer.AddNamedEdgeAsync(
            9L,
            new EdgeInput<long>(1L, 2L, EdgeKind.Directed),
            cancellationToken);

        var discriminator = await host
            .Set<LocalOriginal>()
            .Select(row => EF.Property<string>(row, "OriginalType"))
            .SingleAsync(cancellationToken);

        var selectedCount = await host
            .Set<LocalTphOriginal>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, receipt.Outcome);
        Assert.Equal(9L, receipt.Edge.Key);
        Assert.Equal("selected", discriminator);
        Assert.Equal(1, selectedCount);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
