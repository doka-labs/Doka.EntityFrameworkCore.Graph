namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyComparisonTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Records actual native blocking of an unrelated original without asserting a speed threshold.</summary>
    [Theory]
    [MemberData(nameof(LockCases))]
    public async Task AddEdgeAsync_CompletedLocalWrite_ReportsItsUnrelatedHostRowLockFootprint(
        string target,
        string layout
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => Configure(model, layout),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var setup = database.CreateContext())
        {
            await setup.Database.OpenConnectionAsync(cancellationToken);
            await SeedAsync(setup, 16, Edges("chain"), cancellationToken);

            if (layout is not "direct")
            {
                await using var setupTransaction = await setup.Database.BeginTransactionAsync(cancellationToken);
                await setup
                    .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
                    .InGraph(7L)
                    .RebuildAsync(cancellationToken);

                await setupTransaction.CommitAsync(cancellationToken);
            }
        }

        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        var options = new DbContextOptionsBuilder<WriterReadBasisContext>();
        database.ConfigureOptions(
            options,
            pooling: false,
            reset: true,
            configureServices: static services => services.Replace(
                ServiceDescriptor.Singleton<IModelCacheKeyFactory, WriterReadBasisModelCacheKeyFactory>()));

        await using var audit = new WriterReadBasisContext(options.Options, WriterReadFilterProfile.Flat)
        {
            NativeLockObservationGate = database.NativeLockObservationGate,
        };

        database.TrackContext(audit);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var competingTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var holder = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var waiter = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        var receipt = await host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations()
            .AddEdgeAsync(1L, 16L, cancellationToken);

        var pending = writer.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeEdges` SET `Payload` = 'independent' WHERE `GraphId` = 7 AND `FromId` = 13",
            watchdog.Token);

        WriterLockWaitObservation? wait = null;
        Exception? failure = null;
        var affected = -1;

        try
        {
            while (!pending.IsCompleted)
            {
                watchdog.Token.ThrowIfCancellationRequested();
                wait = await WriterReadBasisFixture.ReadLockWaitAsync(audit, waiter, holder, watchdog.Token);

                if (wait is not null)
                {
                    break;
                }
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        // WHY: Observe the real wait edge before releasing the holder. Cleanup uses an
        // independent token and joins the competitor so a failed diagnostic leaves no task behind.
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        try
        {
            affected = await pending;
        }
        catch (Exception primary)
        {
            failure = GraphReadCleanup.Combine(failure, primary);
        }

        GraphReadCleanup.Throw(failure);
        await competingTransaction.RollbackAsync(cancellationToken);
        _output.WriteLine(
            "ADJACENCY_LOCK_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Layout = layout,
                    CompetingWrite = "unrelated original payload; no graph identity or endpoints changed",
                    NativeWaitObserved = wait is not null,
                    BlockingTable = wait?.Blocking.Table,
                    BlockingIndex = wait?.Blocking.Index,
                    RequestedTable = wait?.Requested.Table,
                    RequestedIndex = wait?.Requested.Index,
                    Limit = "one concrete native schedule; no inferred general lock-range or latency guarantee",
                }));

        // Assert
        Assert.Equal(GraphAddOutcome.Added, receipt.Outcome);
        Assert.Equal(1, affected);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, audit.NativeOpenReaders);
    }
}
