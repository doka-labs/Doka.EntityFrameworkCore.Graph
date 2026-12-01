namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationRollbackTests
{
    /// <summary>Rolls back an already executed original effect while preserving the earlier Host sentinel.</summary>
    [Theory]
    [MemberData(nameof(OriginalEffects))]
    public async Task RemoveAsync_PostDmlCallbackFailure_KeepsOriginalIdentityAndCompleteHostPrefix(
        string target,
        bool remove
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);

        if (remove)
        {
            await GraphLocalEdgeMutationTests.SeedOriginalAsync(setup, cancellationToken);
        }

        var original = new InvalidOperationException("Injected callback after actual authoritative DML.");
        var interceptor = new AfterOriginalEffect(remove, () => throw original);
        await using var host = database.CreateContext(interceptor: interceptor);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeNodes` SET `Payload` = 'host-before' WHERE `GraphId` = 7 AND `Id` = 3",
            cancellationToken);

        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        interceptor.Armed = true;
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (remove)
            {
                await writer
                    .Edge(1L, 2L)
                    .RemoveAsync(cancellationToken);
            }
            else
            {
                await writer.AddEdgeAsync(1L, 2L, cancellationToken);
            }
        });

        var info = GraphFailures.Inspect(original);
        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var sentinel = await host
            .Set<NativeNode>()
            .Where(row => row.Id == 3L)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Same(original, failure);
        Assert.Equal(1, interceptor.ObservedEffects);
        Assert.Equal(1, interceptor.LastAffected);
        Assert.Equal(
            remove
                ? 1
                : 0,
            count);

        Assert.Equal("host-before", sentinel);
        Assert.NotNull(info);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, info.Disposition);
        Assert.Empty(info.CleanupFailures);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.NotNull(
            transaction.GetDbTransaction()
                .Connection);

        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>
    /// Requires actual original readback even when a Host interceptor returns a false affected count.
    /// </summary>
    [Theory]
    [MemberData(nameof(OriginalEffects))]
    public async Task RemoveAsync_SuppressedDmlWithFakeSuccess_CannotProduceAMutationReceipt(
        string target,
        bool remove
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);

        if (remove)
        {
            await GraphLocalEdgeMutationTests.SeedOriginalAsync(setup, cancellationToken);
        }

        var interceptor = new SuppressOriginalEffect(remove);
        await using var host = database.CreateContext(interceptor: interceptor);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (remove)
            {
                await writer
                    .Edge(1L, 2L)
                    .RemoveAsync(cancellationToken);
            }
            else
            {
                await writer.AddEdgeAsync(1L, 2L, cancellationToken);
            }
        });

        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        var rejected = Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejected.Reason);
        Assert.Equal(1, interceptor.SuppressedEffects);
        Assert.Equal(
            remove
                ? 1
                : 0,
            count);

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            Assert.IsType<GraphFailureInfo>(GraphFailures.Inspect(rejected))
                .Disposition);
    }
}
