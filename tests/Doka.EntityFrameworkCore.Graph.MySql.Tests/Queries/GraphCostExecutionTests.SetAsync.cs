namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCostExecutionTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Sets typed values with actual no-op/version/group effects and Host rollback ownership.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task SetAsync_TypedSet_PreservesVersionsNoopsDirectEffectsAndOuterRollback(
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
        await SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO `CostEdges` (`Id`,`FromId`,`ToId`) VALUES (1,1,2)",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = host
            .Graph<CostGraph>()
            .InGraph(7L)
            .Structural();

        await scope
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var writer = scope.Mutations();
        var before = await writer
            .Edge(1)
            .ReadVersionAsync(cancellationToken);

        GraphDirectEdgeChangeKind? effect = null;

        // Act
        var unchanged = await writer
            .Edge(1)
            .IfVersion(before)
            .WithCosts(s_longCosts)
            .SetAsync(1L, cancellationToken);

        var same = await writer
            .Edge(1)
            .ReadVersionAsync(cancellationToken);

        await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (group, callbackCancellationToken) =>
                {
                    await group
                        .Edge(1)
                        .IfVersion(before)
                        .WithCosts(s_longCosts)
                        .SetAsync(9007199254740993L, callbackCancellationToken);

                    await group
                        .Edge(1)
                        .WithCosts(s_decimalCosts)
                        .SetAsync(0.1234567890123456789m, callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    var rows = await effects.DirectEdges!.ToListAsync(callbackCancellationToken);
                    Assert.Equal(2, rows.Count);
                    Assert.All(rows, row => Assert.Equal(GraphDirectEdgeChangeKind.DataChanged, row.Kind));
                    effect = rows[0].Kind;
                },
                cancellationToken);

        var after = await writer
            .Edge(1)
            .ReadVersionAsync(cancellationToken);

        await Assert.ThrowsAsync<GraphMutationRejectedException>(() => writer
            .Edge(1)
            .IfVersion(before)
            .WithCosts(s_longCosts)
            .SetAsync(9007199254740993L, cancellationToken));

        var integer = await scope
            .WithCosts(s_longCosts)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken);

        var fraction = await scope
            .WithCosts(s_decimalCosts)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken);

        await transaction.RollbackAsync(cancellationToken);

        var longCostAfterRollback = await host
            .Set<CostEdge>()
            .Select(row => row.LongCost)
            .SingleAsync(cancellationToken);

        var decimalCostAfterRollback = await host
            .Set<CostEdge>()
            .Select(row => row.DecimalCost)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Unchanged, unchanged.Outcome);
        Assert.Equal(before.Export(), same.Export());
        Assert.NotEqual(before.Export(), after.Export());
        Assert.Equal(GraphDirectEdgeChangeKind.DataChanged, effect);
        Assert.Equal(9007199254740993L, integer.Path!.Cost);
        Assert.Equal(0.1234567890123456789m, fraction.Path!.Cost);
        Assert.Equal(1L, longCostAfterRollback);
        Assert.Equal(1m, decimalCostAfterRollback);

        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
