namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyHostSaveTests
{
    /// <summary>Changing an endpoint replaces the exact old contribution before publishing the new one.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_HostEndpoint_UpdateReplacesTheDerivedOriginalAtomically(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, original: true);
        await using var context = database.CreateContext();
        var edge = await context
            .Set<NativeEdge>()
            .SingleAsync(cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        edge.ToId = 3;

        // Act
        var saved = await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        var graph = context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Structural();

        var old = await graph.CanReachAsync(1L, 2L, cancellationToken);
        var current = await graph.CanReachAsync(1L, 3L, cancellationToken);
        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_SimpleArc`",
            cancellationToken);

        // Assert
        Assert.Equal(1, saved);
        Assert.False(old);
        Assert.True(current);
        Assert.Equal(1, arcs);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Removing an actual original does not leave stale derived ownership or orientations.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_HostDelete_RemovesTheActualDerivedContribution(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, original: true);
        await using var context = database.CreateContext();
        var edge = await context
            .Set<NativeEdge>()
            .SingleAsync(cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Remove(edge);

        // Act
        var saved = await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_SimpleArc`",
            cancellationToken);

        var originals = await context
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(1, saved);
        Assert.Equal(0, arcs);
        Assert.Equal(0, originals);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A native duplicate cannot leave one of the batch's originals or arcs committed.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_AConflictingHostBatch_RestoresTheWholeOriginalAndDerivedPrefix(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.AddRange(
            new NativeEdge
            {
                GraphId = 7,
                FromId = 1,
                ToId = 2,
                TenantId = 1,
                Enabled = true,
            },
            new NativeEdge
            {
                GraphId = 7,
                FromId = 1,
                ToId = 2,
                TenantId = 1,
                Enabled = true,
            });

        // Act
        var failure = await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken));

        var originals =
            await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `NativeEdges`", cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_SimpleArc`",
            cancellationToken);

        // Assert
        Assert.NotNull(failure);
        Assert.Equal(0, originals);
        Assert.Equal(0, arcs);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, GraphFailures.Inspect(failure)!.Disposition);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A Host delegate's failure keeps its identity while the coordinated saved prefix rolls back.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_AHostFailureAfterEfExecution_PreservesIdentityAndRollsBackBothRelations(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Add(
            new NativeEdge
            {
                GraphId = 7,
                FromId = 1,
                ToId = 2,
                TenantId = 1,
                Enabled = true,
            });

        var injected = new InvalidOperationException("after actual EF save");

        // Act
        var failure = await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
            async saveCancellationToken =>
            {
                await context.SaveChangesAsync(saveCancellationToken);

                throw injected;
            },
            cancellationToken));

        var originals =
            await MaintenanceFixture.ScalarAsync(context, "SELECT COUNT(*) FROM `NativeEdges`", cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_SimpleArc`",
            cancellationToken);

        // Assert
        Assert.Same(injected, failure);
        Assert.Equal(0, originals);
        Assert.Equal(0, arcs);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, GraphFailures.Inspect(failure!)!.Disposition);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>EF's immutable scoped witness key rejects an attempted Host scope move before any graph
    /// effect.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_HostOriginalScope_MovePreservesEfImmutableKeyContractAndBothScopes(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, original: true);
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeGraphs` (`Id`)
            VALUES (8);INSERT INTO `NativeNodes` (`GraphId`,`Id`,`TenantId`,`Enabled`)
            VALUES (8,1,0,1),(8,2,0,1)
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(8L)
            .Structural()
            .RebuildAsync(cancellationToken);

        var original = await context
            .Set<NativeEdge>()
            .SingleAsync(cancellationToken);

        original.GraphId = 8;

        // Act
        var failure = await Record.ExceptionAsync(async () => await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken));

        var previous = await context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Structural()
            .CanReachAsync(1L, 2L, cancellationToken);

        var current = await context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(8L)
            .Structural()
            .CanReachAsync(1L, 2L, cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_SimpleArc`",
            cancellationToken);

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Contains("part of a key", failure.Message, StringComparison.Ordinal);
        Assert.True(previous);
        Assert.False(current);
        Assert.Equal(1, arcs);
        Assert.Equal(
            7,
            (await context
                .Set<NativeEdge>()
                .AsNoTracking()
                .SingleAsync(cancellationToken)).GraphId);

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>One actual saved original contributes to every retained compatible generation.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task SaveGraphHostChangesAsync_HostInsert_UpdatesEveryGenuineRetainedCompatibleGeneration(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        var descriptor = GraphBinding.Create(context, typeof(GraphLocalEdgeMutationTests.LocalGraph))
            .Descriptor;

        var generation = descriptor.Adjacency!.Tables.Single(table => table.Role is GraphAdjacencyTableRole.Generation);
        var entity = context.Model.FindEntityType(generation.EntityName)!;
        var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
        var sql = context.GetService<ISqlGenerationHelper>();
        var columns = entity
            .GetProperties()
            .ToArray();

        var targetColumns = string.Join(
            ",",
            columns.Select(property =>
                sql.DelimitIdentifier(property.GetColumnName(table)!)));

        var sourceColumns = string.Join(
            ",",
            columns.Select(property => property.Name is "Generation"
                ? "2"
                : sql.DelimitIdentifier(property.GetColumnName(table)!)));

        // WHY: The clone is an actually empty covered generation. Every varying identifier
        // comes from the finalized model and is quoted by EF's native SQL identifier helper.
        var cloneSql = $$"""
            INSERT INTO `HostAdj_Generation` ({{targetColumns}})
            SELECT {{sourceColumns}}
            FROM `HostAdj_Generation`
            WHERE `Generation` = 1;UPDATE `HostAdj_Scope` SET `NextGeneration` = 3
            """;

        await context.Database.ExecuteSqlRawAsync(cloneSql, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Add(
            new NativeEdge
            {
                GraphId = 7,
                FromId = 1,
                ToId = 2,
                TenantId = 1,
                Enabled = true,
            });

        // Act
        await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `HostAdj_SimpleArc`",
            cancellationToken);

        var represented = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(DISTINCT `Generation`) FROM `HostAdj_SimpleArc`",
            cancellationToken);

        var reaches = await context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Structural()
            .CanReachAsync(1L, 2L, cancellationToken);

        // Assert
        Assert.Equal(2, arcs);
        Assert.Equal(2, represented);
        Assert.True(reaches);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
