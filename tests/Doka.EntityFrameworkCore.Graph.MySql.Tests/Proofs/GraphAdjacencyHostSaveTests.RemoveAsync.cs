namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyHostSaveTests
{
    /// <summary>A concurrent Host update respects a local removal under compatible shared header locks.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task RemoveAsync_Host_UpdateAndLocalRemoveWaitOnTheOriginalWithoutLosingAtomicity(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, original: true);
        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        var options = new DbContextOptionsBuilder<WriterReadBasisContext>();
        database.ConfigureOptions(
            options,
            pooling: false,
            reset: true,
            configureServices: static services =>
                services.Replace(
                    ServiceDescriptor.Singleton<
                        IModelCacheKeyFactory, WriterReadBasisModelCacheKeyFactory>()));

        await using var audit = new WriterReadBasisContext(options.Options, WriterReadFilterProfile.Flat)
        {
            NativeLockObservationGate = database.NativeLockObservationGate,
        };

        database.TrackContext(audit);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        var strictSnapshot = await MySqlTestSessionFacts.ReadSnapshotProfileAsync(host, cancellationToken);
        await using var hostTransaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await using var writerTransaction = await writer.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var original = await host
            .Set<NativeEdge>()
            .SingleAsync(cancellationToken);

        original.ToId = 3;
        var holder = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        var waiter = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);
        Task<int>? pending = null;
        WriterLockWaitObservation? blocked;
        Exception? failure;

        // Act
        try
        {
            await writer
                .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
                .InGraph(7L)
                .Mutations()
                .Edge(1L, 2L)
                .RemoveAsync(cancellationToken);

            // WHY: The awaited mutation or Host-save operation finishes its callback before this context is disposed.
            // ReSharper disable once AccessToDisposedClosure
            pending = host.SaveGraphHostChangesAsync(
                host.SaveChangesAsync,
                watchdog.Token);

            blocked = await WriterReadBasisFixture.WaitForLockAsync(audit, pending, waiter, holder, watchdog.Token);
            await writerTransaction.CommitAsync(cancellationToken);
            failure = await Record.ExceptionAsync(async () => await pending);
        }
        finally
        {
            if (pending is not null
                && !pending.IsCompleted)
            {
                await writerTransaction.RollbackAsync(CancellationToken.None);
                _ = await Record.ExceptionAsync(async () => await pending);
            }
        }

        await using var oracle = database.CreateContext();
        await oracle.Database.OpenConnectionAsync(cancellationToken);
        var originals =
            await MaintenanceFixture.ScalarAsync(oracle, "SELECT COUNT(*) FROM `NativeEdges`", cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            oracle,
            "SELECT COUNT(*) FROM `HostAdj_SimpleArc`",
            cancellationToken);

        var hostActive = await MySqlTestSessionFacts.ReadTransactionActiveAsync(host, cancellationToken);
        TestContext.Current.TestOutputHelper?.WriteLine(
            "Native conflict profile: target={0}, strictSnapshot={1}, hostActive={2}",
            target,
            strictSnapshot?.ToString() ?? "unavailable",
            hostActive);

        // Assert
        Assert.Contains(
            "NativeEdges",
            Assert.IsType<WriterLockWaitObservation>(blocked)
                .Requested.Table,
            StringComparison.Ordinal);

        if (strictSnapshot is true)
        {
            Assert.Equal(
                1020,
                Assert.IsType<MySqlException>(failure)
                    .Number);

            Assert.Equal(GraphRollbackDisposition.HostAlreadyRolledBack, GraphFailures.Inspect(failure)!.Disposition);
            Assert.False(hostActive);
        }
        else
        {
            // WHY: Strict snapshot defaults differ between MariaDB versions and is absent on MySQL.
            // Without it, the current locking read sees the deletion and EF rejects the zero-row UPDATE.
            Assert.IsType<DbUpdateConcurrencyException>(failure);
            Assert.Equal(
                GraphRollbackDisposition.ScopeRolledBackHostUsable,
                GraphFailures.Inspect(failure)!.Disposition);

            Assert.True(hostActive);
        }

        Assert.Equal(0, originals);
        Assert.Equal(0, arcs);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(hostTransaction, host.Database.CurrentTransaction);
    }
}
