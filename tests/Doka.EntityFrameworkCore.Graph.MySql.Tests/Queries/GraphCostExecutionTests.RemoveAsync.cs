namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCostExecutionTests
{
    /// <summary>Rejects a removed incarnation even after the same logical edge and cost return.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveAsync_CostSetRechecksOriginalIncarnationAfter_RemoveAndReinsert(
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

        // Act
        await writer
            .Edge(1)
            .RemoveAsync(cancellationToken);

        await writer
            .Edge(1)
            .EnsureAsync(new EdgeInput<long>(1, 2), cancellationToken);

        var after = await writer
            .Edge(1)
            .ReadVersionAsync(cancellationToken);

        await Assert.ThrowsAsync<GraphMutationRejectedException>(() => writer
            .Edge(1)
            .IfVersion(before)
            .WithCosts(s_longCosts)
            .SetAsync(1L, cancellationToken));

        var valid = await writer
            .Edge(1)
            .IfVersion(after)
            .WithCosts(s_longCosts)
            .SetAsync(1L, cancellationToken);

        await writer
            .Edge(1)
            .WithCosts(s_signedLongCosts)
            .SetAsync(-3L, cancellationToken);

        await writer
            .Edge(1)
            .WithCosts(s_signedDecimalCosts)
            .SetAsync(-0.1234567890123456789m, cancellationToken);

        var signed = await scope
            .WithCosts(s_signedLongCosts)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken);

        var fraction = await scope
            .WithCosts(s_signedDecimalCosts)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken);

        // Assert
        Assert.NotEqual(before.Export(), after.Export());
        Assert.Equal(GraphChangeOutcome.Unchanged, valid.Outcome);
        Assert.Equal(-3L, signed.Path!.Cost);
        Assert.Equal(-0.1234567890123456789m, fraction.Path!.Cost);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
