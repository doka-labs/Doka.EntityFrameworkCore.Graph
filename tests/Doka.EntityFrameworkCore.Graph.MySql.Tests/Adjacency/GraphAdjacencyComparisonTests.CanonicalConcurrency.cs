namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyComparisonTests
{
    /// <summary>Exercises both protected representations after actual commit and actual rollback.</summary>
    public static TheoryData<string, string, bool> CanonicalWriterSchedules
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var target = 0; target < targets.Count; target++)
            {
                foreach (var layout in new[] { "canonical-original", "directed-pair-guard" })
                {
                    cases.Add(targets[target].Alias, layout, false);
                    cases.Add(targets[target].Alias, layout, true);
                }
            }

            return cases;
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Requires a real native wait between reverse public writers and proves the committed identity.</summary>
    [Theory]
    [MemberData(nameof(CanonicalWriterSchedules))]
    public async Task AddEdgeAsync_ReversePublicWriters_PreserveOneOriginalAfterThePredecessorCommitsOrRollsBack(
        string target,
        string layout,
        bool commit
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureCanonicalSignature(model, layout),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var setup = database.CreateContext())
        {
            await setup.Database.OpenConnectionAsync(cancellationToken);
            await SeedCanonicalSignatureAsync(setup, cancellationToken);

            if (layout is "directed-pair-guard")
            {
                await using var initialization = await setup.Database.BeginTransactionAsync(cancellationToken);
                await setup
                    .Graph<CanonicalSignatureGraph>()
                    .InGraph(7L)
                    .RebuildAsync(cancellationToken);

                await initialization.CommitAsync(cancellationToken);
            }
        }

        await using var holder = database.CreateContext();
        await using var contender = database.CreateContext();
        await using var audit = CanonicalObserver(database);
        await holder.Database.OpenConnectionAsync(cancellationToken);
        await contender.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var firstTransaction = await holder.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await using var secondTransaction = await contender.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var from = new NativeCode("r\u00e9sum\u00e9 ");
        var to = new NativeCode("target");
        var firstThread = ((MySqlConnection)holder.Database.GetDbConnection()).ServerThread;
        var secondThread = ((MySqlConnection)contender.Database.GetDbConnection()).ServerThread;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);
        Task<GraphEdgeAddReceipt<long, NativeCode, SimpleEdgeKey<NativeCode>>>? pending = null;
        GraphEdgeAddReceipt<long, NativeCode, SimpleEdgeKey<NativeCode>>? first = null;
        GraphEdgeAddReceipt<long, NativeCode, SimpleEdgeKey<NativeCode>>? second = null;
        WriterLockWaitObservation? wait = null;
        Exception? failure = null;

        // Act
        try
        {
            first = await holder
                .Graph<CanonicalSignatureGraph>()
                .InGraph(7L)
                .Mutations()
                .AddEdgeAsync(from, to, watchdog.Token);

            pending = contender
                .Graph<CanonicalSignatureGraph>()
                .InGraph(7L)
                .Mutations()
                .AddEdgeAsync(new NativeCode("TARGET"), new NativeCode("RESUME"), watchdog.Token);

            wait = await WriterReadBasisFixture.WaitForLockAsync(
                audit,
                pending,
                secondThread,
                firstThread,
                watchdog.Token);

            if (commit)
            {
                await firstTransaction.CommitAsync(watchdog.Token);
            }
            else
            {
                await firstTransaction.RollbackAsync(watchdog.Token);
            }

            second = await pending;
            await secondTransaction.CommitAsync(watchdog.Token);
        }
        catch (Exception unexpected)
        {
            failure = unexpected;
        }
        finally
        {
            // WHY: Release the holder and join its actual contender before fixture disposal, including failed probes.
            failure = await RollbackCanonicalAsync(firstTransaction, failure);

            if (pending is not null)
            {
                try
                {
                    await pending;
                }
                catch (Exception pendingFailure)
                {
                    if (!ReferenceEquals(failure, pendingFailure))
                    {
                        failure = GraphReadCleanup.Combine(failure, pendingFailure);
                    }
                }
            }

            failure = await RollbackCanonicalAsync(secondTransaction, failure);
        }

        GraphReadCleanup.Throw(failure);
        await using var observer = database.CreateContext();
        var stored = await observer
            .Set<CanonicalSignatureOriginal>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        _output.WriteLine(
            "CANONICAL_WRITER_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Server = database.ServerFacts.Version,
                    Layout = layout,
                    PredecessorCommitted = commit,
                    Wait = wait,
                    FirstOutcome = first?.Outcome,
                    SecondOutcome = second?.Outcome,
                    Originals = stored.Count,
                }));

        // Assert
        Assert.Equal(GraphAddOutcome.Added, first?.Outcome);
        Assert.Equal(
            commit
                ? GraphAddOutcome.AlreadyPresent
                : GraphAddOutcome.Added,
            second?.Outcome);

        var storedRow = Assert.Single(stored);
        var actualWait = Assert.IsType<WriterLockWaitObservation>(wait);
        Assert.Equal(firstThread, actualWait.BlockingThreadId);
        Assert.Equal(secondThread, actualWait.WaitingThreadId);
        Assert.Equal(
            commit
                ? from
                : to,
            storedRow.From);

        Assert.Equal(
            commit
                ? to
                : from,
            storedRow.To);

        Assert.Equal(storedRow.From, second?.Edge.Source);
        Assert.Equal(storedRow.To, second?.Edge.Target);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, audit.NativeOpenReaders);
    }

    private static WriterReadBasisContext CanonicalObserver(
        NativeDatabase database
    )
    {
        var options = new DbContextOptionsBuilder<WriterReadBasisContext>();
        database.ConfigureOptions(
            options,
            pooling: false,
            reset: true,
            configureServices: static services => services.Replace(
                ServiceDescriptor.Singleton<IModelCacheKeyFactory, WriterReadBasisModelCacheKeyFactory>()));

        var context = new WriterReadBasisContext(options.Options, WriterReadFilterProfile.Flat)
        {
            NativeLockObservationGate = database.NativeLockObservationGate,
        };

        database.TrackContext(context);

        return context;
    }

    private static async Task<Exception?> RollbackCanonicalAsync(
        IDbContextTransaction transaction,
        Exception? failure
    )
    {
        if (transaction.GetDbTransaction()
            .Connection is null)
        {
            return failure;
        }

        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch (Exception cleanup)
        {
            return GraphReadCleanup.Combine(failure, cleanup);
        }

        return failure;
    }
}
