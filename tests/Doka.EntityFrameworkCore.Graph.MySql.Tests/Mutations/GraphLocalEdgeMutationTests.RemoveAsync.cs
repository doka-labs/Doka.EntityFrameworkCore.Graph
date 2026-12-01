namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLocalEdgeMutationTests
{
    /// <summary>Deletes the actual authoritative original and treats a later absence as an ordinary outcome.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveAsync_Public_RemoveDeletesOneActualOriginal(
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
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedOriginalAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var edge = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations()
            .Edge(1L, 2L);

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await edge.RemoveAsync(cancellationToken);
        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.Removed, receipt.Outcome);
        Assert.Equal(new SimpleEdgeKey<long>(1L, 2L, EdgeKind.Directed), receipt.Key);
        Assert.Equal(0, count);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Single(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("DELETE FROM `NativeEdges`", StringComparison.Ordinal));
    }

    /// <summary>
    /// Returns ordinary structural absence after validating the existing graph and both node references.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveAsync_Public_RemoveReportsOrdinaryAbsenceWithValidRequiredReferences(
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
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var edge = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations()
            .Edge(1L, 2L);

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await edge.RemoveAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.AlreadyAbsent, receipt.Outcome);
        Assert.Equal(new SimpleEdgeKey<long>(1L, 2L, EdgeKind.Directed), receipt.Key);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("DELETE FROM", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Checks required principals even when the addressed structural edge has no original.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveAsync_PublicAbsentSimpleEdge_DoesNotHideAMissingRequiredNode(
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
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var edge = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations()
            .Edge(1L, 99L);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => edge.RemoveAsync(cancellationToken));
        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphReferenceRole.Node,
            Assert.IsType<GraphReferenceException>(failure)
                .Role);

        Assert.Equal(0, count);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("DELETE FROM", StringComparison.Ordinal));
    }

    /// <summary>Does not turn a missing required graph population into an already-absent named edge.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveAsync_PublicNamedAbsence_StillRequiresTheActualGraphInstance(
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
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var edge = host
            .Graph<LocalNamedGraph>()
            .InGraph(99L)
            .Mutations()
            .Edge(9L);

        // Act
        var failure = await Record.ExceptionAsync(() => edge.RemoveAsync(cancellationToken));
        var count = await host
            .Set<LocalOriginal>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphReferenceRole.Graph,
            Assert.IsType<GraphReferenceException>(failure)
                .Role);

        Assert.Equal(0, count);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Removes one independently addressed relationship while keeping a parallel original intact.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveAsync_PublicNamed_RemoveKeepsOtherOriginalsBetweenTheSameEndpoints(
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
            """
            INSERT INTO `LocalOriginals` (`LogicalId`,`GraphId`,`FromId`,`ToId`,`Kind`)
            VALUES (0,7,1,2,0),(1,7,1,2,0)
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var edge = host
            .Graph<LocalNamedGraph>()
            .InGraph(7L)
            .Mutations()
            .Edge(0L);

        // Act
        var receipt = await edge.RemoveAsync(cancellationToken);
        var remaining = await host
            .Set<LocalOriginal>()
            .Select(row => row.LogicalId)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.Removed, receipt.Outcome);
        Assert.Equal(0L, receipt.Key);
        Assert.Equal(1L, remaining);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
