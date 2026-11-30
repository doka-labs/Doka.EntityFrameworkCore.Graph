namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises the productive current-source helper independently of writer and guard receipts.</summary>
public sealed class GraphWriteReadBasisTests
{
    private const string SharedName = "CurrentSource.Shared";
    private static readonly int[] s_expectedInt11 = [1, 1];
    private static readonly string[] s_expectedStringBeforeSecond = ["before", "second"];
    private static readonly long[] s_expectedLong11L = [11L];
    private static readonly long[] s_expectedLong22L = [22L];
    private static readonly string[] s_expectedStringBefore = ["before"];
    private static readonly CurrentScopeKey s_scope = new(1, 7);
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    public GraphWriteReadBasisTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }

    /// <summary>Separates typed, converted, named and selected-leaf TPH roots.</summary>
    public static TheoryData<string, string> Profiles
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var profile in new[] { "flat", "converted", "shared", "tph" })
                {
                    cases.Add(target.Alias, profile);
                }
            }

            return cases;
        }
    }

    /// <summary>Tests genuinely old views under both explicit native snapshot settings.</summary>
    public static TheoryData<string, string, bool> FreshnessProfiles
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var profile in new[] { "flat", "converted", "shared", "tph" })
                {
                    cases.Add(target.Alias, profile, false);
                    cases.Add(target.Alias, profile, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Separates real update/delete conflicts under each actual locking clause.</summary>
    public static TheoryData<string, bool, bool> Locks
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var updateLock in new[] { false, true })
                {
                    cases.Add(target.Alias, updateLock, false);
                    cases.Add(target.Alias, updateLock, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Separates operation cancellation from retained-state exhaustion.</summary>
    public static TheoryData<string, bool> Interruptions
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Distinguishes missing, partial and null required physical address inputs.</summary>
    public static TheoryData<string, string> InvalidAddresses
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "count");
                cases.Add(target.Alias, "partial");
                cases.Add(target.Alias, "null");
            }

            return cases;
        }
    }

    /// <summary>Separates actual source/global predicates that vary without any protected row changing.</summary>
    public static TheoryData<string, string> VolatilePredicates
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var profile in new[]
                    {
                        "random",
                        "global-utc",
                        "local",
                        "global-today",
                        "offset-utc",
                        "global-offset-local",
                    })
                {
                    cases.Add(target.Alias, profile);
                }
            }

            return cases;
        }
    }

    /// <summary>Exercises complete point and scope cursors above each unsigned type's signed range.</summary>
    public static TheoryData<string, string, bool> UnsignedRoots
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var profile in new[] { "uint", "ulong" })
                {
                    cases.Add(target.Alias, profile, false);
                    cases.Add(target.Alias, profile, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Separates changed participation and physical absence after establishing a real old view.</summary>
    public static TheoryData<string, string, string> ParticipationChanges
    {
        get
        {
            var cases = new TheoryData<string, string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var profile in new[] { "flat", "converted", "shared", "tph" })
                {
                    cases.Add(target.Alias, profile, "disabled");
                    cases.Add(target.Alias, profile, "deleted");
                    cases.Add(target.Alias, profile, "missing");
                }
            }

            return cases;
        }
    }

    /// <summary>Observes later participating, excluded and sibling rows under actual one-row scope pages.</summary>
    public static TheoryData<string, string, long> ScopedFootprints
    {
        get
        {
            var cases = new TheoryData<string, string, long>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "flat", 102);
                cases.Add(target.Alias, "flat", 103);
                cases.Add(target.Alias, "tph", 102);
                cases.Add(target.Alias, "tph", 103);
                cases.Add(target.Alias, "tph", 107);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(FreshnessProfiles))]
    public async Task ReadAsync_ActualCurrentScalarRoots_ObserveExternalPayloadOrTheNativeSnapshotAbort(
        string target,
        string profile,
        bool snapshot
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, profile, cancellationToken);
        await using var host = database.CreateContext();
        await OpenProfileAsync(host, snapshot, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var old = await Query(host, profile)
            .Where(row => row.Tenant == 1 && row.Graph == 7 && row.StorageId == 101)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        await using var writer = database.CreateContext();
        var affected = await Query(writer, profile)
            .Where(row => row.Tenant == 1 && row.Graph == 7 && row.StorageId == 101)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.Payload, "after"), cancellationToken);

        var source = Source(host);
        var unchangedRead = await OrdinaryPayload(host, source, IdFor(1))
            .SingleAsync(cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 16 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var root = Address(frame, source, IdFor(1));
        string? current = null;
        var count = 0;
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            using var rows = await root.ReadAsync(execution, 1, cancellationToken);

            count = rows?.Count ?? 0;

            if (rows is { Count: > 0 })
            {
                current = (string?)root.Value(rows[0], source.Metadata.FindProperty("Payload")!);
            }
        });

        // WHY: Release root before the following parent proof/frame finalization (if (error is not null)); otherwise
        // retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();

        if (error is not null)
        {
            await frame.CompensateAsync(error, cancellationToken);
        }
        else
        {
            await frame.CompleteAsync(cancellationToken);
        }

        // WHY: The Act phase deliberately closes frame before Assert.Equal("before", old); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal("before", old);
        Assert.Equal("before", unchangedRead);
        Assert.Equal(1, affected);

        if (snapshot && database.Target.IsMariaDb)
        {
            Assert.Equal(
                1020,
                Assert.IsType<MySqlException>(error)
                    .Number);

            Assert.False(facts.FinalTransactionActive);
            Assert.False(facts.MarkerRolledBack);
        }
        else
        {
            Assert.Null(error);
            Assert.Equal(1, count);
            Assert.Equal("after", current);
            Assert.Same(transaction, host.Database.CurrentTransaction);
        }

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "LOCK IN SHARE MODE",
                StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task ReadAsync_ScopePages_PreserveGlobalSourceDiscriminatorAndCompleteCoordinateMeaning(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, profile, cancellationToken);
        await using var host = database.CreateContext();
        await OpenProfileAsync(host, false, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var source = Source(host);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            GraphInstanceKey.Of(s_scope),
            MySqlGraphWriterLock.Share);

        List<Guid> ids = [];
        List<byte> kinds = [];
        List<int> pageCounts = [];
        List<string?> payloads = [];
        using var observation = database.Probe.Observe();

        // Act
        while (true)
        {
            using var rows = await root.ReadAsync(execution, 1, cancellationToken);

            if (rows is null)
            {
                break;
            }

            pageCounts.Add(rows.Count);

            if (rows.Count == 0)
            {
                break;
            }

            var values = rows[0];
            var parts = root.Components(source.Key!, values);
            kinds.Add((byte)parts[0]!);
            ids.Add((Guid)parts[1]!);
            payloads.Add((string?)root.Value(values, source.Metadata.FindProperty("Payload")!));
        }

        // WHY: Release root before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal(new[] { IdFor(1), IdFor(2) }, ids); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(new[] { IdFor(1), IdFor(2) }, ids);

        // WHY: These are binary test values spelled as bytes, not text.
        // ReSharper disable once UseUtf8StringLiteral
        Assert.Equal(new[] { (byte)0, (byte)0 }, kinds);
        Assert.Equal(s_expectedInt11, pageCounts);
        Assert.Equal(s_expectedStringBeforeSecond, payloads);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                " > @after",
                StringComparison.Ordinal));

        Assert.Contains(database.Probe.Commands, command => command.Sql.Contains("Payload", StringComparison.Ordinal));
        Assert.DoesNotContain(database.Probe.Commands, command => command.Kind == "nonquery");
    }

    [Theory]
    [MemberData(nameof(Locks))]
    public async Task ReadAsync_FullScalarProjection_RetainsNoncoveredUpdateAndDeleteProtectionUntilHostEnd(
        string target,
        bool updateLock,
        bool delete
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var audit = Observer(database);
        await OpenProfileAsync(host, false, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var holderId = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var writerId = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var source = Source(host);
        using var root = Address(frame, source, IdFor(1), updateLock);
        Task<int>? pending = null;
        WriterLockWaitObservation? wait;
        var hostEnded = false;
        string? payload = null;
        int count;
        int affected;
        Exception? actFailure = null;
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);

        // Act
        try
        {
            using (var rows = await root.ReadAsync(execution, 1, cancellationToken))
            {
                count = rows?.Count ?? 0;

                if (rows is { Count: > 0 })
                {
                    payload = (string?)root.Value(rows[0], source.Metadata.FindProperty("Payload")!);
                }
            }

            // WHY: Release root before the following parent proof/frame finalization (await
            // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
            // completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            root.Dispose();
            await frame.CompleteAsync(cancellationToken);

            // WHY: The Act phase deliberately closes frame before var selected = Query(writer, "flat") and the
            // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the
            // Act phase throws.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
            var selected = Query(writer, "flat")
                .Where(row => row.Tenant == 1 && row.Graph == 7 && row.StorageId == 101);

            pending = delete
                ? selected.ExecuteDeleteAsync(watchdog.Token)
                : selected.ExecuteUpdateAsync(
                    update => update.SetProperty(row => row.Payload, "writer"),
                    watchdog.Token);

            wait = await WriterReadBasisFixture.WaitForLockAsync(audit, pending, writerId, holderId, watchdog.Token);
            await transaction.RollbackAsync(cancellationToken);
            hostEnded = true;
            affected = await pending;
            await writerTransaction.CommitAsync(cancellationToken);
        }
        catch (Exception failure)
        {
            actFailure = failure;

            if (!facts.GatesReleased)
            {
                facts.RecordPrimary(failure);
            }

            throw;
        }
        finally
        {
            // WHY: The Act phase deliberately closes root before var failure = await
            // GraphReadCleanup.CaptureAsync(frame, actFailure); and the subsequent native-state/cleanup assertions;
            // the using declaration remains a failure-path owner if the Act phase throws.
            // ReSharper disable once DisposeOnUsingVariable
            root.Dispose();
            var failure = await GraphReadCleanup.CaptureAsync(frame, actFailure);

            if (!hostEnded)
            {
                try
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                }
                catch (Exception cleanup)
                {
                    failure = GraphReadCleanup.Combine(failure, cleanup);
                }
            }

            if (pending is not null)
            {
                try
                {
                    // WHY: Release the holder before draining its competitor, preserving independent
                    // cleanup failures through the existing aggregation authority rather than hiding them.
                    await pending;
                }
                catch (Exception cleanup)
                {
                    if (!ReferenceEquals(cleanup, actFailure))
                    {
                        failure = GraphReadCleanup.Combine(failure, cleanup);
                    }
                }
            }

            if (!ReferenceEquals(failure, actFailure))
            {
                GraphReadCleanup.Throw(failure);
            }
        }

        await using var observer = database.CreateContext();
        var current = await Query(observer, "flat")
            .Where(row => row.StorageId == 101 && row.Tenant == 1 && row.Graph == 7)
            .Select(row => row.Payload)
            .SingleOrDefaultAsync(cancellationToken);

        // Assert
        Assert.Equal("before", payload);
        Assert.Equal(1, count);
        var blocked = Assert.IsType<WriterLockWaitObservation>(wait);
        Assert.Equal(holderId, blocked.BlockingThreadId);
        Assert.Equal(writerId, blocked.WaitingThreadId);
        Assert.Equal("LOCK WAIT", blocked.WaitingState);
        Assert.Contains("CurrentNodes", blocked.Blocking.Table, StringComparison.Ordinal);
        Assert.True(facts.GatesReleased);
        Assert.True(facts.CompletionValidated);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(1, affected);
        Assert.Equal(
            delete
                ? null
                : "writer",
            current);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, audit.NativeOpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BeginTransactionAsync_CachedWriterFactories_UseEachExecutingHostsNamedTenantAndEnabledFilters(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            hostFilters: true,
            configure: null,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.AddRange(
                new NativeNode
                {
                    StorageId = 101,
                    GraphId = 7,
                    Id = 11,
                    TenantId = 1,
                    Enabled = true,
                },
                new NativeNode
                {
                    StorageId = 102,
                    GraphId = 7,
                    Id = 22,
                    TenantId = 2,
                    Enabled = true,
                },
                new NativeNode
                {
                    StorageId = 103,
                    GraphId = 7,
                    Id = 33,
                    TenantId = 1,
                    Enabled = false,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var first = database.CreateContext(tenant: 1);
        await using var second = database.CreateContext(tenant: 2);
        var contexts = new[] { first, second };
        List<long[]> results = [];
        using var observation = database.Probe.Observe();

        // Act
        foreach (var context in contexts)
        {
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
            var facts = new MySqlGraphMutationBoundary();
            await using var frame = await MySqlGraphMutationScope.OpenAsync(
                context
                    .Graph<NativeDirectedGraph>()
                    .InGraph(7)
                    .Binding,
                execution,
                facts,
                cancellationToken);

            var source = GraphModelMapping
                .Get(context.Model, typeof(NativeDirectedGraph))
                .Sources
                .Single(item =>
                    item.Kind is GraphSourceKind.Node);

            using var root = MySqlGraphWriterSourceQuery.BindScope(
                frame,
                source,
                GraphInstanceKey.Of(7L),
                MySqlGraphWriterLock.Share);

            List<long> ids = [];

            using (var rows = await root.ReadAsync(execution, 8, cancellationToken))
            {
                for (var index = 0; index < (rows?.Count ?? 0); index++)
                {
                    ids.Add((long)root.Value(rows![index], source.Metadata.FindProperty("Id")!)!);
                }
            }

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            results.Add(ids.ToArray());

            // WHY: Release root before the following parent proof/frame finalization (await
            // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
            // completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            root.Dispose();
            await frame.CompleteAsync(cancellationToken);

            // WHY: The Act phase deliberately closes frame before await transaction.RollbackAsync(cancellationToken);
            // and the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner
            // if the Act phase throws.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
            await transaction.RollbackAsync(cancellationToken);
        }

        // Assert
        Assert.Same(first.Model, second.Model);
        Assert.Equal(s_expectedLong11L, results[0]);
        Assert.Equal(s_expectedLong22L, results[1]);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(first.ChangeTracker.Entries());
        Assert.Empty(second.ChangeTracker.Entries());
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BindScope_IndependentOldViewRuleDependencies_RequireTheirCoordinatedHostReadBasis(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            hostFilters: true,
            accessRuleFilter: true,
            configure: null,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext(tenant: 1))
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.Add(
                new NativeNode
                {
                    StorageId = 101,
                    GraphId = 7,
                    Id = 11,
                    TenantId = 1,
                    Enabled = true,
                });

            seed.Add(
                new NativeAccessRule
                {
                    Id = 1,
                    GraphId = 7,
                    NodeId = 11,
                    TenantId = 1,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext(tenant: 1);
        await OpenProfileAsync(host, false, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var old = await host
            .Set<NativeNode>()
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        await using var writer = database.CreateContext(tenant: 1);
        var affected = await writer
            .AccessRules
            .Where(rule => rule.Id == 1)
            .ExecuteDeleteAsync(cancellationToken);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var source = GraphModelMapping
            .Get(host.Model, typeof(NativeDirectedGraph))
            .Sources
            .Single(item =>
                item.Kind is GraphSourceKind.Node);

        using var observation = database.Probe.Observe();

        // Act
        var error = Record.Exception(() => MySqlGraphWriterSourceQuery.BindScope(

            // WHY: Record.Exception completes this read-basis check while the captured frame remains owned.
            // ReSharper disable once AccessToDisposedClosure
            frame,
            source,
            GraphInstanceKey.Of(7L),
            MySqlGraphWriterLock.Share));

        // Assert
        Assert.Equal(s_expectedLong11L, old);
        Assert.Equal(1, affected);
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Empty(database.Probe.Commands);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(VolatilePredicates))]
    public async Task BindScope_VolatilePredicates_RequireAnIndependentReadBasisBeforeProtectedSourceWork(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, profile, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        List<string?> ordinary;
        int ordinaryMaterializations;
        int ordinaryReaders;
        int ordinaryCommands;

        using (database.Probe.Observe())
        {
            ordinary = await OrdinaryPayload(host, Source(host), IdFor(1))
                .ToListAsync(cancellationToken);

            ordinaryMaterializations = database.Probe.HostMaterializations;
            ordinaryReaders = database.Probe.OpenReaders;
            ordinaryCommands = database.Probe.Commands.Count;
        }

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var source = Source(host);
        using var observation = database.Probe.Observe();

        // Act
        var error = Record.Exception(() => MySqlGraphWriterSourceQuery.BindScope(

            // WHY: Record.Exception completes this volatile-basis check while the captured frame remains owned.
            // ReSharper disable once AccessToDisposedClosure
            frame,
            source,
            GraphInstanceKey.Of(s_scope),
            MySqlGraphWriterLock.Share));

        // Assert
        Assert.Equal(s_expectedStringBefore, ordinary);
        Assert.Equal(0, ordinaryMaterializations);
        Assert.Equal(0, ordinaryReaders);
        Assert.True(ordinaryCommands > 0);
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Empty(database.Probe.Commands);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BindScope_StableCapturedParametersAndRowLocalLike_RemainSupportedByProtectedSources(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "stable", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var source = Source(host);
        using var observation = database.Probe.Observe();

        // Act
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            GraphInstanceKey.Of(s_scope),
            MySqlGraphWriterLock.Share);

        Guid? id = null;
        string? payload = null;
        int? count;

        using (var rows = await root.ReadAsync(execution, 8, cancellationToken))
        {
            count = rows?.Count;

            if (rows is { Count: > 0 })
            {
                id = (Guid)root.Value(rows[0], source.Metadata.FindProperty("PublicId")!)!;
                payload = (string?)root.Value(rows[0], source.Metadata.FindProperty("Payload")!);
            }
        }

        // WHY: Release root before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal(1, count); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(1, count);
        Assert.Equal(IdFor(2), id);
        Assert.Equal("second", payload);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Empty(facts.CleanupFailures);
        Assert.True(facts.CompletionValidated);
    }

    [Theory]
    [MemberData(nameof(Interruptions))]
    public async Task ReadAsync_CancellationOrStateExhaustion_ClosesScalarReadersAndReleasesOwnedPositions(
        string target,
        bool cancel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = cancel
                    ? 8
                    : 0,
            },
            operation.Token);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var root = Address(frame, Source(host), IdFor(1));

        if (cancel)
        {
            await operation.CancelAsync();
        }

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await root.ReadAsync(execution, 4, cancellationToken);
        });

        // WHY: Release root before the following parent proof/frame finalization (await frame.CompensateAsync(error!,
        // cancellationToken);); otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        await frame.CompensateAsync(error!, cancellationToken);

        // Assert
        if (cancel)
        {
            Assert.Equal(
                operation.Token,
                Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                    .CancellationToken);
        }
        else
        {
            var budget = Assert.IsType<GraphBudgetExceededException>(error);
            Assert.True(execution.IsOwnedBudgetFailure(budget));
            Assert.Equal(GraphBudgetKind.RetainedSearchStates, budget.Budget);
        }

        Assert.Equal(0, execution.RetainedRecords);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.MarkerRolledBack);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_An_EmptyFilteredScopeCompletesWithOnlyItsRequiredMetadataSummary(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);

        // WHY: Fresh native index qualification retains one summary before discovering an empty scope.
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var root = Address(frame, Source(host), IdFor(3));

        // Act
        using var rows = await root.ReadAsync(execution, 1, cancellationToken);

        // WHY: The Act phase deliberately closes root before Assert.Null(rows); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();

        // Assert
        Assert.Null(rows);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_AWriterRoot_CannotChargeAnIndependentExecutionClockOrBudget(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var root = Address(frame, Source(host), IdFor(1));
        var foreign = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await root.ReadAsync(foreign, 1, cancellationToken);
        });

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Empty(database.Probe.Commands);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_WriterRuntimeFacts_ReuseTheSameConsumedTableBatchCache(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var source = Source(host);
        using var first = Address(frame, source, IdFor(1));
        using var second = Address(frame, source, IdFor(2));
        int firstCount;
        int secondCount;
        using var observation = database.Probe.Observe();

        // Act
        using (var rows = await first.ReadAsync(execution, 1, cancellationToken))
        {
            firstCount = rows?.Count ?? 0;
        }

        // WHY: The Act phase deliberately closes first before using (var rows = await second.ReadAsync(execution, 1,
        // cancellationToken)) and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        first.Dispose();

        using (var rows = await second.ReadAsync(execution, 1, cancellationToken))
        {
            secondCount = rows?.Count ?? 0;
        }

        // WHY: Release second before the following parent proof/frame finalization (var runtime = await
        // frame.GetRuntimeFactsAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        second.Dispose();
        var runtime = await frame.GetRuntimeFactsAsync(cancellationToken);
        var reused = await frame.GetRuntimeFactsAsync(cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal(1, firstCount); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(1, firstCount);
        Assert.Equal(1, secondCount);
        Assert.Same(runtime, reused);
        Assert.Single(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "SELECT VERSION(), DATABASE(), @@innodb_page_size",
                StringComparison.Ordinal));

        Assert.Single(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "SELECT requested.Ordinal, actual.ENGINE",
                StringComparison.Ordinal));

        Assert.Single(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                MySqlTestSessionFacts.IsMariaDb(host)
                    ? "SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE, TEMPORARY, ENGINE"
                    : "SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE, NULL AS TEMPORARY, ENGINE",
                StringComparison.Ordinal));

        Assert.Equal(database.Name, runtime.Database);
        Assert.Equal(MySqlTestSessionFacts.IsMariaDb(host), runtime.IsMariaDb);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_AFinishedFrame_RejectsMoreReadsWhileOwnedCursorCleanupRemainsAvailable(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var root = Address(frame, Source(host), IdFor(1));

        using (var rows = await root.ReadAsync(execution, 1, cancellationToken))
        {
            _ = rows?.Count;
        }

        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before var retainedBefore = execution.RetainedRecords; and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var retainedBefore = execution.RetainedRecords;
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await root.ReadAsync(execution, 1, cancellationToken);
        });

        // WHY: The Act phase deliberately closes root before Assert.IsType<InvalidOperationException>(error); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(1, retainedBefore);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Empty(database.Probe.Commands);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.True(facts.GatesReleased);
    }

    [Theory]
    [MemberData(nameof(InvalidAddresses))]
    public async Task BindAddress_IncompleteOrNullRequiredAddresses_AreRejectedBeforeNativeSourceWork(
        string target,
        string variant
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var source = Source(host);
        var property = source.Metadata.FindProperty(
            variant is "partial"
                ? "Tenant"
                : "PublicId")!;

        object?[] values = variant switch
        {
            "count" => [],
            "partial" => [1L],
            _ => [null],
        };

        using var observation = database.Probe.Observe();

        // Act
        var error = Record.Exception(() =>
        {
            using var unexpected = MySqlGraphWriterSourceQuery.BindAddress(

                // WHY: Record.Exception finishes this address check and any temporary root cleanup before the frame is
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                frame,
                source,
                GraphInstanceKey.Of(s_scope),
                [property],
                values,
                MySqlGraphWriterLock.Share);
        });

        // Assert
        Assert.Equal(
            variant is "partial"
                ? GraphQueryFailureReason.UnsupportedCombination
                : GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Empty(database.Probe.Commands);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task GetRuntimeFactsAsync_CachedNativeFacts_DoNotBypassTheFrameCancellationGuard(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), operation.Token);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        _ = await frame.GetRuntimeFactsAsync(cancellationToken);
        await operation.CancelAsync();
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => await frame.GetRuntimeFactsAsync(cancellationToken));
        var forwardCommands = database.Probe.Commands;
        await frame.CompensateAsync(error!, cancellationToken);

        // Assert
        Assert.Equal(
            operation.Token,
            Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                .CancellationToken);

        Assert.Empty(forwardCommands);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.MarkerRolledBack);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task
        EnsureTransactionalAsync_ActualNontransactionalConsumption_IsRejectedWithoutCachingQualificationSuccess(
            string target
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var runtime = await frame.GetRuntimeFactsAsync(cancellationToken);
        var table = host.Model.FindEntityType(typeof(EngineProbe))!;
        using var observation = database.Probe.Observe();

        // Act
        var first = await Record.ExceptionAsync(async () => await runtime.EnsureTransactionalAsync(
            frame.Lease,
            execution,
            [table],
            cancellationToken));

        var second = await Record.ExceptionAsync(async () => await runtime.EnsureTransactionalAsync(
            frame.Lease,
            execution,
            [table],
            cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.IncompatibleReadView,
            Assert.IsType<GraphQueryException>(first)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.IncompatibleReadView,
            Assert.IsType<GraphQueryException>(second)
                .Reason);

        Assert.Equal(
            2,
            database.Probe.Commands.Count(command => command.Sql.Contains(
                "information_schema.TABLES",
                StringComparison.Ordinal)));

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(UnsignedRoots))]
    public async Task ReadAsync_UnsignedNativePointAndScopePages_PreserveTheUpperDomainAndParameterSignedness(
        string target,
        string profile,
        bool point
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, profile, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var source = Source(host);
        var name = profile is "uint"
            ? nameof(CurrentRow.UIntId)
            : nameof(CurrentRow.ULongId);

        var property = source.Metadata.FindProperty(name)!;
        var first = profile is "uint"
            ? (object)(uint.MaxValue - 6)
            : ulong.MaxValue - 6;

        var physical = source.Metadata.FindPrimaryKey()!.Properties;
        var values = new[] { 1L, 7L, first };
        using var root = point
            ? MySqlGraphWriterSourceQuery.BindAddress(
                frame,
                source,
                GraphInstanceKey.Of(s_scope),
                physical,
                values,
                MySqlGraphWriterLock.Share)
            : MySqlGraphWriterSourceQuery.BindScope(
                frame,
                source,
                GraphInstanceKey.Of(s_scope),
                MySqlGraphWriterLock.Share);

        List<object?> locators = [];
        List<Guid> ids = [];
        using var observation = database.Probe.Observe();

        // Act
        while (true)
        {
            using var rows = await root.ReadAsync(execution, 1, cancellationToken);

            if (rows is null)
            {
                break;
            }

            locators.Add(root.Value(rows[0], property));
            ids.Add((Guid)root.Value(rows[0], source.Metadata.FindProperty(nameof(CurrentRow.PublicId))!)!);
        }

        // WHY: Release root before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal( and the subsequent native-state/cleanup
        // assertions; the using declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(
            point
                ? new[] { IdFor(1) }
                : [IdFor(1), IdFor(2)],
            ids);

        Assert.Equal(first, locators[0]);
        Assert.All(
            locators,
            value => Assert.True(
                profile is "uint"
                    ? Assert.IsType<uint>(value) > int.MaxValue
                    : Assert.IsType<ulong>(value) > long.MaxValue));

        var native = database
            .Probe
            .Commands
            .SelectMany(command => command.Parameters)
            .Where(parameter => parameter.Value is uint or ulong)
            .ToArray();

        Assert.NotEmpty(native);
        Assert.All(
            native,
            parameter => Assert.Equal(
                profile is "uint"
                    ? DbType.UInt32
                    : DbType.UInt64,
                parameter.DbType));

        Assert.Equal(
            profile is "uint"
                ? "int unsigned"
                : "bigint unsigned",
            property.GetRelationalTypeMapping()
                .StoreTypeNameBase);

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    [Theory]
    [MemberData(nameof(ParticipationChanges))]
    public async Task ReadAsync_CurrentRoots_ExcludeExternalParticipationChangesAndDeletionFromAnActualOldView(
        string target,
        string profile,
        string change
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, profile, cancellationToken);
        await using var host = database.CreateContext();
        await OpenProfileAsync(host, false, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var source = Source(host);
        var before = await OrdinaryPayload(host, source, IdFor(1))
            .ToListAsync(cancellationToken);

        await using var writer = database.CreateContext();
        var selected = Query(writer, profile)
            .Where(row => row.Tenant == 1 && row.Graph == 7 && row.StorageId == 101);

        var affected = change switch
        {
            "disabled" => await selected.ExecuteUpdateAsync(
                update => update.SetProperty(row => row.Enabled, false),
                cancellationToken),
            "deleted" => await selected.ExecuteUpdateAsync(
                update => update.SetProperty(row => row.Deleted, true),
                cancellationToken),
            _ => await selected.ExecuteDeleteAsync(cancellationToken),
        };

        await using var independent = database.CreateContext();
        var fresh = await OrdinaryPayload(independent, Source(independent), IdFor(1))
            .ToListAsync(cancellationToken);

        var old = await OrdinaryPayload(host, source, IdFor(1))
            .ToListAsync(cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var root = Address(frame, source, IdFor(1));
        using var observation = database.Probe.Observe();

        // Act
        using var current = await root.ReadAsync(execution, 1, cancellationToken);

        // WHY: Release root before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal(s_expectedStringBefore, before); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(s_expectedStringBefore, before);
        Assert.Equal(s_expectedStringBefore, old);
        Assert.Equal(1, affected);
        Assert.Empty(fresh);
        Assert.Null(current);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "LOCK IN SHARE MODE",
                StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_SuccessiveOneRowPages_ReuseOneCursorAtTheExactThreeRecordBoundary(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var source = Source(host);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            GraphInstanceKey.Of(s_scope),
            MySqlGraphWriterLock.Share);

        List<long?> during = [];
        List<long?> after = [];
        List<Guid> ids = [];

        // Act
        while (true)
        {
            using (var rows = await root.ReadAsync(execution, 1, cancellationToken))
            {
                if (rows is null)
                {
                    break;
                }

                during.Add(execution.RetainedRecords);
                ids.Add((Guid)root.Value(rows[0], source.Metadata.FindProperty(nameof(CurrentRow.PublicId))!)!);
            }

            after.Add(execution.RetainedRecords);
        }

        var afterEnd = execution.RetainedRecords;

        // WHY: Release root before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal(new[] { IdFor(1), IdFor(2) }, ids); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(new[] { IdFor(1), IdFor(2) }, ids);
        Assert.Equal(new long?[] { 3L, 3L }, during);
        Assert.Equal(new long?[] { 1L, 1L }, after);
        Assert.Equal(0, afterEnd);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(facts.CleanupFailures);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_AFailedSuccessorMaterialization_TerminatesAndClearsTheSingleOwnedCursor(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var materialization = new SuccessorMaterialization();
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => Configure(model, "flat", materialization),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(
                new CurrentScope
                {
                    Tenant = 1,
                    Graph = 7,
                });

            seed.AddRange(Row("flat", 101, IdFor(1), "before"), Row("flat", 102, IdFor(2), "second"));
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var root =
            MySqlGraphWriterSourceQuery.BindScope(
                frame,
                Source(host),
                GraphInstanceKey.Of(s_scope),
                MySqlGraphWriterLock.Share);

        int? first;

        using (var rows = await root.ReadAsync(execution, 1, cancellationToken))
        {
            first = rows?.Count;
        }

        var firstDecodes = materialization.Calls;
        materialization.ThrowNext = true;
        MySqlGraphRows<object?[]>? published = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
            published = await root.ReadAsync(execution, 1, cancellationToken));

        var afterFailure = execution.RetainedRecords;
        var readersAfterFailure = database.Probe.OpenReaders;
        using var terminal = await root.ReadAsync(execution, 1, cancellationToken);
        published?.Dispose();

        // WHY: Release root before the following parent proof/frame finalization (await frame.CompensateAsync();
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        await frame.CompensateAsync(
            error ?? new InvalidOperationException("The successor unexpectedly succeeded."),
            cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal(1, first); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(1, first);
        Assert.True(firstDecodes > 0);
        Assert.Equal(firstDecodes + 1, materialization.Calls);
        Assert.Same(materialization.Failure, error);
        Assert.Null(published);
        Assert.Null(terminal);
        Assert.Equal(0, afterFailure);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, readersAfterFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Empty(facts.CleanupFailures);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_ScalarCommandFailure_ClearsTheCursorAndUnpublishedRowReservations(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        var interceptor = new ScalarReadFailure();
        await using var host = database.CreateContext(interceptor: interceptor);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var root =
            MySqlGraphWriterSourceQuery.BindScope(
                frame,
                Source(host),
                GraphInstanceKey.Of(s_scope),
                MySqlGraphWriterLock.Share);

        int? first;

        using (var rows = await root.ReadAsync(execution, 1, cancellationToken))
        {
            first = rows?.Count;
        }

        interceptor.Armed = true;
        MySqlGraphRows<object?[]>? published = null;

        // Act
        var error = await Record.ExceptionAsync(async () =>
            published = await root.ReadAsync(execution, 1, cancellationToken));

        var afterFailure = execution.RetainedRecords;
        published?.Dispose();

        // WHY: Release root before the following parent proof/frame finalization (await frame.CompensateAsync();
        // otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        await frame.CompensateAsync(
            error
            ?? new InvalidOperationException("The scalar command unexpectedly succeeded."),
            cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal(1, first); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(1, first);
        Assert.Same(interceptor.Failure, error);
        Assert.Equal(1, interceptor.Attempts);
        Assert.Null(published);
        Assert.Equal(0, afterFailure);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(facts.MarkerRolledBack);
        Assert.Empty(facts.CleanupFailures);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_CancellationAfterTheActualScalarReader_OpensPublishesNoBatchAndReleasesOwnership(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        var barrier = new ScalarReaderBarrier();
        await using var host = database.CreateContext(interceptor: barrier);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(watchdog.Token);
        var execution = new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 3 }, operation.Token);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var root =
            MySqlGraphWriterSourceQuery.BindScope(
                frame,
                Source(host),
                GraphInstanceKey.Of(s_scope),
                MySqlGraphWriterLock.Share);

        MySqlGraphRows<object?[]>? published = null;
        Exception? error;
        int opened;
        long? during;
        long? afterFailure;
        using var observation = database.Probe.Observe();

        // Act
        var pending = root
            .ReadAsync(execution, 1, operation.Token)
            .AsTask();

        try
        {
            await barrier.Reached.WaitAsync(watchdog.Token);
            opened = database.Probe.OpenReaders;
            during = execution.RetainedRecords;
            await operation.CancelAsync();
        }
        finally
        {
            // WHY: Return the already open reader to EF before draining cancellation; awaiting inside
            // the unreleased interceptor would create a cycle and prevent reader cleanup.
            barrier.Release();
            error = await Record.ExceptionAsync(async () => published = await pending);
            afterFailure = execution.RetainedRecords;
            published?.Dispose();

            // WHY: Release root before the following parent proof/frame finalization (await frame.CompensateAsync();
            // otherwise retained child ownership changes the tested completion/accounting boundary.
            // ReSharper disable once DisposeOnUsingVariable
            root.Dispose();
        }

        await frame.CompensateAsync(
            error
            ?? new InvalidOperationException("The interrupted read unexpectedly succeeded."),
            cancellationToken);

        // WHY: The explicit release of frame creates the expired/released-owner state tested by the following
        // operation (Assert.Equal(1, opened);); automatic scope cleanup occurs too late.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(1, opened);

        // WHY: The prepared query has released its metadata owner before native dispatch. The
        // real page is allocated after this callback; only the genuine cursor exists here.
        Assert.Equal(1L, Assert.IsType<long>(during));
        Assert.True(barrier.OrdinarySource);
        Assert.Equal(
            operation.Token,
            Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                .CancellationToken);

        Assert.Null(published);
        Assert.True(barrier.Reader!.IsClosed);
        Assert.Equal(0L, Assert.IsType<long>(afterFailure));
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Empty(facts.CleanupFailures);
    }

    [Theory]
    [MemberData(nameof(ScopedFootprints))]
    public async Task ReadAsync_OneRowScope_PagesRecordNativePlansAndActualLaterRowLockFootprints(
        string target,
        string profile,
        long competingId
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, profile, cancellationToken);
        await using var host = database.CreateContext();
        await using var writer = database.CreateContext();
        await using var audit = Observer(database);
        await OpenProfileAsync(host, false, cancellationToken);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(audit, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await using var writerTransaction = await writer.Database.BeginTransactionAsync(cancellationToken);
        var holderId = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var writerId = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var source = Source(host);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            GraphInstanceKey.Of(s_scope),
            MySqlGraphWriterLock.Share);

        using var observation = database.Probe.Observe();
        using var watchdog = TestExecutionPolicy.CreateWatchdog(cancellationToken);
        Task<int>? pending = null;
        WriterLockWaitObservation? wait = null;
        NativeCommandObservation page;
        string plan;
        Guid? first = null;
        int count;
        long? retainedDuring;
        int affected;
        bool completedBeforeHostEnd;
        var hostEnded = false;
        Exception? actFailure = null;

        // Act
        try
        {
            using (var rows = await root.ReadAsync(execution, 1, cancellationToken))
            {
                count = rows?.Count ?? 0;
                retainedDuring = execution.RetainedRecords;

                if (rows is { Count: > 0 })
                {
                    first = (Guid)root.Value(rows[0], source.Metadata.FindProperty(nameof(CurrentRow.PublicId))!)!;
                }
            }

            // WHY: Root is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            root.Dispose();
            await frame.CompleteAsync(cancellationToken);

            // WHY: The Act phase deliberately closes frame before page = database.Probe.Commands.Single(command =>
            // command.Sql.Contains( and the subsequent native-state/cleanup assertions; the using declaration remains
            // a failure-path owner if the Act phase throws.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
            page = database.Probe.Commands.Single(command => command.Sql.Contains(
                    "CurrentNodes",
                    StringComparison.Ordinal)
                && command.Sql.Contains("LOCK IN SHARE MODE", StringComparison.Ordinal)
                && command.Sql.Contains(") AS `wire`", StringComparison.Ordinal)
                && command.Sql.Contains("LIMIT", StringComparison.Ordinal));

            plan = await ExplainAsync(host, page, cancellationToken);
            pending = writer
                .Set<CurrentRow>()
                .IgnoreQueryFilters()
                .Where(row => row.Tenant == 1 && row.Graph == 7 && row.StorageId == competingId)
                .ExecuteUpdateAsync(update => update.SetProperty(row => row.Payload, "footprint"), watchdog.Token);

            while (!pending.IsCompleted)
            {
                wait = await WriterReadBasisFixture.ReadLockWaitAsync(audit, writerId, holderId, watchdog.Token);

                if (wait is not null)
                {
                    break;
                }
            }

            completedBeforeHostEnd = pending.IsCompleted;
            await transaction.RollbackAsync(cancellationToken);
            hostEnded = true;
            affected = await pending;
            await writerTransaction.CommitAsync(cancellationToken);
        }
        catch (Exception failure)
        {
            actFailure = failure;

            if (!facts.GatesReleased)
            {
                facts.RecordPrimary(failure);
            }

            throw;
        }
        finally
        {
            // WHY: Root is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once DisposeOnUsingVariable
            root.Dispose();
            var failure = await GraphReadCleanup.CaptureAsync(frame, actFailure);

            if (!hostEnded)
            {
                try
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                }
                catch (Exception cleanup)
                {
                    failure = GraphReadCleanup.Combine(failure, cleanup);
                }
            }

            if (pending is not null)
            {
                try
                {
                    // WHY: A failed observation still releases the holder before joining its competitor.
                    await pending;
                }
                catch (Exception cleanup)
                {
                    if (!ReferenceEquals(cleanup, actFailure))
                    {
                        failure = GraphReadCleanup.Combine(failure, cleanup);
                    }
                }
            }

            if (!ReferenceEquals(failure, actFailure))
            {
                GraphReadCleanup.Throw(failure);
            }
        }

        await using var independent = database.CreateContext();
        var current = await independent
            .Set<CurrentRow>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(row => row.Tenant == 1 && row.Graph == 7 && row.StorageId == competingId)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        _output.WriteLine("Native scoped SQL (client page size 1): " + page.Sql);
        _output.WriteLine("Native EXPLAIN estimates, not measured rows examined: " + plan);
        _output.WriteLine(
            "Profile="
            + profile
            + "; competitor="
            + competingId.ToString(CultureInfo.InvariantCulture)
            + "; completed before Host end="
            + completedBeforeHostEnd
            + "; observed native wait="
            + (wait is not null));

        // Assert
        Assert.Equal(1, count);
        Assert.Equal(IdFor(1), first);
        Assert.Equal(3L, Assert.IsType<long>(retainedDuring));
        Assert.Contains("Payload", page.Sql, StringComparison.Ordinal);
        Assert.Contains("LIMIT", page.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.True(MySqlExplainFacts.HasNativeSelectPlan(plan));
        Assert.Contains("\"table_name\"", plan, StringComparison.Ordinal);
        Assert.Equal(wait is null, completedBeforeHostEnd);

        if (wait is not null)
        {
            // WHY: A factual wait outside the returned page demonstrates broader native protection;
            // it does not contradict or strengthen the separate client-owned row bound.
            Assert.Equal(holderId, wait.BlockingThreadId);
            Assert.Equal(writerId, wait.WaitingThreadId);
            Assert.Equal("LOCK WAIT", wait.WaitingState);
            Assert.Contains("CurrentNodes", wait.Blocking.Table, StringComparison.Ordinal);
        }

        Assert.Equal(1, affected);
        Assert.Equal("footprint", current);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, audit.NativeOpenReaders);
        Assert.Empty(facts.CleanupFailures);
        Assert.True(facts.CompletionValidated);
    }

    private static async Task<string> ExplainAsync(
        NativeContext host,
        NativeCommandObservation page,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = $$"""EXPLAIN FORMAT=JSON {{page.Sql}}""";

        // WHY: Replay the captured page parameters in their original native binding order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < page.Parameters.Count; index++)
        {
            var value = page.Parameters[index];
            command.Parameters.Add(
                new MySqlParameter
                {
                    ParameterName = value.Name,
                    DbType = value.DbType,
                    MySqlDbType = Enum.Parse<MySqlDbType>(value.NativeType),
                    Size = value.Size,
                    Precision = value.Precision,
                    Scale = value.Scale,
                    Value = value.Value ?? DBNull.Value,
                });
        }

        return await MySqlExplainFacts.ReadLinearJsonAsync(command, cancellationToken);
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        string profile,
        CancellationToken cancellationToken
    )
    {
        var database = await _servers.CreateDatabaseAsync(
            target,
            model => Configure(model, profile),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var seed = database.CreateContext();
            seed.AddRange(
                new CurrentScope
                {
                    Tenant = 1,
                    Graph = 7,
                },
                new CurrentScope
                {
                    Tenant = 1,
                    Graph = 8,
                },
                new CurrentScope
                {
                    Tenant = 2,
                    Graph = 7,
                });

            var rows = new[]
            {
                Row(profile, 101, IdFor(1), "before"),
                Row(profile, 102, IdFor(2), "second"),
                Row(profile, 103, IdFor(3), "disabled", enabled: false),
                Row(profile, 104, IdFor(4), "deleted", deleted: true),
                Row(profile, 105, IdFor(5), "other-scope", graph: 8),
                Row(profile, 106, IdFor(6), "other-tenant", tenant: 2),
            };

            if (profile is "shared")
            {
                seed
                    .Set<CurrentRow>(SharedName)
                    .AddRange(rows);
            }
            else
            {
                // WHY: The callee only reads this params array; nothing is stored into it.
                // ReSharper disable once CoVariantArrayConversion
                seed.AddRange(rows);
            }

            if (profile is "tph")
            {
                seed.Add(
                    new CurrentSibling
                    {
                        Tenant = 1,
                        Graph = 7,
                        StorageId = 107,
                        PublicId = IdFor(7),
                        Enabled = true,
                        Payload = "sibling",
                    });
            }

            await seed.SaveChangesAsync(cancellationToken);

            return database;
        }
        catch (Exception primary)
        {
            var failure = await GraphReadCleanup.CaptureAsync(database, primary);
            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    private static CurrentRow Row(
        string profile,
        long storage,
        Guid id,
        string payload,
        bool enabled = true,
        bool deleted = false,
        long tenant = 1,
        long graph = 7
    )
    {
        var row = profile is "tph"
            ? new CurrentLeaf { Note = "leaf-note" }
            : new CurrentRow();

        row.Tenant = tenant;
        row.Graph = graph;
        row.StorageId = storage;
        row.UIntId = uint.MaxValue - (uint)(107 - storage);
        row.ULongId = ulong.MaxValue - (ulong)(107 - storage);
        row.PublicId = id;
        row.Enabled = enabled;
        row.Deleted = deleted;
        row.Payload = payload;

        return row;
    }

    private static IQueryable<CurrentRow> Query(
        NativeContext context,
        string profile
    ) => profile switch
    {
        "shared" => context.Set<CurrentRow>(SharedName),
        "tph" => context.Set<CurrentLeaf>(),
        _ => context.Set<CurrentRow>(),
    };

    private static GraphSourceDescriptor Source(
        NativeContext context
    ) => GraphModelMapping
        .Get(
            context.Model,
            typeof(CurrentGraph))
        .Sources
        .Single(source => source.Kind is GraphSourceKind.HostNode);

    private static IQueryable<string?> OrdinaryPayload(
        NativeContext context,
        GraphSourceDescriptor source,
        Guid id
    )
    {
        var root = MySqlGraphSourceQuery.Root(context, source, GraphInstanceKey.Of(s_scope));
        var row = Expression.Parameter(source.Metadata.ClrType, "ordinary");
        var identity = GraphRelationalProjection.Property(row, source.Metadata.FindProperty("PublicId")!);
        root = MySqlGraphSourceQuery.Where(
            root,
            Expression.Lambda(
                GraphRelationalProjection.Equal(
                    identity,
                    GraphRelationalProjection.Parameter(id, typeof(Guid))),
                row));

        return MySqlGraphSourceQuery.Select<string?>(
            root,
            Expression.Lambda(GraphRelationalProjection.Property(row, source.Metadata.FindProperty("Payload")!), row));
    }

    private static MySqlGraphWriterSourceQuery.BoundRoot Address(
        MySqlGraphMutationScope frame,
        GraphSourceDescriptor source,
        Guid id,
        bool updateLock = false
    ) => MySqlGraphWriterSourceQuery.BindAddress(
        frame,
        source,
        GraphInstanceKey.Of(s_scope),
        [source.Metadata.FindProperty("PublicId")!],
        [id],
        updateLock
            ? MySqlGraphWriterLock.Update
            : MySqlGraphWriterLock.Share);

    private static async Task OpenProfileAsync(
        NativeContext context,
        bool snapshot,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(context, snapshot, cancellationToken);
    }

    internal static WriterReadBasisContext Observer(
        NativeDatabase database
    )
    {
        var options = new DbContextOptionsBuilder<WriterReadBasisContext>();
        database.ConfigureOptions(
            options,
            false,
            true,
            configureServices: static services =>
                services.Replace(
                    ServiceDescriptor.Singleton<
                        IModelCacheKeyFactory, WriterReadBasisModelCacheKeyFactory>()));

        var observer = new WriterReadBasisContext(options.Options, WriterReadFilterProfile.Flat)
        {
            NativeLockObservationGate = database.NativeLockObservationGate,
        };

        database.TrackContext(observer);

        return observer;
    }

    private static Guid IdFor(
        int value
    ) => new(value, 0, 0, new byte[8]);

    private static void Configure(
        ModelBuilder model,
        string profile,
        SuccessorMaterialization? materialization = null
    )
    {
        model
            .Entity<CurrentScope>()
            .ToTable("CurrentScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Graph,
            });

        var row = profile is "shared"
            ? model.SharedTypeEntity<CurrentRow>(SharedName)
            : model.Entity<CurrentRow>();

        row
            .ToTable("CurrentNodes")
            .UseStorageEngine("InnoDB");

        if (profile is "uint")
        {
            row.HasKey(value => new
            {
                value.Tenant,
                value.Graph,
                value.UIntId,
            });

            row
                .Property(value => value.UIntId)
                .ValueGeneratedNever();
        }
        else
        {
            row.Ignore(value => value.UIntId);
        }

        if (profile is "ulong")
        {
            row.HasKey(value => new
            {
                value.Tenant,
                value.Graph,
                value.ULongId,
            });

            row
                .Property(value => value.ULongId)
                .ValueGeneratedNever();
        }
        else
        {
            row.Ignore(value => value.ULongId);
        }

        if (profile is not ("uint" or "ulong"))
        {
            row.HasKey(value => new
            {
                value.Tenant,
                value.Graph,
                value.StorageId,
            });
        }

        row
            .Property(value => value.StorageId)
            .ValueGeneratedNever();

        row
            .Property(value => value.PublicId)
            .ValueGeneratedNever();

        row
            .Property(value => value.Payload)
            .HasMaxLength(512);

        if (materialization is not null)
        {
            // WHY: Native key snapshots do not call Host comparers. A real model decoder failure
            // exercises successor row ownership without reintroducing key decoding or reencoding.
            row
                .Property(value => value.Payload)
                .HasConversion(
                    new ValueConverter<string?, string?>(
                        value => value,
                        value => value == null
                            ? null
                            : materialization.Decode(value)));
        }

        row.HasAlternateKey(value => new
        {
            value.Tenant,
            value.Graph,
            value.PublicId,
        });

        row.HasQueryFilter("SoftDelete", value => !value.Deleted);

        if (profile.StartsWith("global-", StringComparison.Ordinal))
        {
            row.HasQueryFilter("Volatile", Predicate(profile[7..]));
        }

        if (profile is "converted")
        {
            // WHY: Doka configures charset on the actual table. Converted GUIDs and their endpoints
            // need the same ASCII character domain for their explicit binary comparison.
            row.HasCharSet("ascii");
            row
                .Property(value => value.PublicId)
                .HasConversion<string>()
                .HasColumnType("char(36)")
                .UseCollation("ascii_bin");
        }

        if (profile is "tph")
        {
            row
                .HasDiscriminator<string>("RowKind")
                .HasValue<CurrentLeaf>("leaf")
                .HasValue<CurrentSibling>("sibling");

            model
                .Entity<CurrentLeaf>()
                .Property(value => value.Note)
                .HasMaxLength(512);
        }
        else
        {
            model.Ignore<CurrentLeaf>();
            model.Ignore<CurrentSibling>();
        }

        model
            .Entity<CurrentEdge>()
            .ToTable("CurrentEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(value => new
            {
                value.Tenant,
                value.Graph,
                value.StorageId,
            });

        model
            .Entity<CurrentEdge>()
            .Property(value => value.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<EngineProbe>()
            .ToTable("EngineProbe")
            .UseStorageEngine("MyISAM")
            .HasKey(value => value.Id);

        if (profile is "converted")
        {
            model
                .Entity<CurrentEdge>()
                .HasCharSet("ascii");

            model
                .Entity<CurrentEdge>()
                .Property(value => value.From)
                .HasConversion<string>()
                .HasColumnType("char(36)")
                .UseCollation("ascii_bin");

            model
                .Entity<CurrentEdge>()
                .Property(value => value.To)
                .HasConversion<string>()
                .HasColumnType("char(36)")
                .UseCollation("ascii_bin");
        }

        var scope = GraphKey.Components(
            (CurrentScopeKey value) => new
            {
                value.Tenant,
                value.Graph,
            },
            parts => new CurrentScopeKey(parts.Tenant, parts.Graph));

        var key = GraphKey.Components(
            (CurrentNodeKey value) => new
            {
                value.Kind,
                value.Id,
            },
            parts => new CurrentNodeKey(parts.Kind, parts.Id));

        model.HasGraph<CurrentGraph>(graph =>
        {
            graph.IsDirected();
            graph.Instances<CurrentScope>(source => source
                .HasGraphKey(
                    scope,
                    value => new
                    {
                        value.Tenant,
                        value.Graph,
                    }));

            if (profile is "tph")
            {
                graph.HostNodes<CurrentLeaf>(source => source
                    .HasGraphKey(
                        scope,
                        value => new
                        {
                            value.Tenant,
                            value.Graph,
                        })
                    .HasNodeKey(
                        key,
                        value => new
                        {
                            Kind = (byte)0,
                            Id = value.PublicId,
                        })
                    .WhereSource(value => value.Enabled));
            }
            else if (profile is "shared")
            {
                graph.HostNodes<CurrentRow>(
                    SharedName,
                    source => source
                        .HasGraphKey(
                            scope,
                            value => new
                            {
                                value.Tenant,
                                value.Graph,
                            })
                        .HasNodeKey(
                            key,
                            value => new
                            {
                                Kind = (byte)0,
                                Id = value.PublicId,
                            })
                        .WhereSource(value => value.Enabled));
            }
            else
            {
                graph.HostNodes<CurrentRow>(source => source
                    .HasGraphKey(
                        scope,
                        value => new
                        {
                            value.Tenant,
                            value.Graph,
                        })
                    .HasNodeKey(
                        key,
                        value => new
                        {
                            Kind = (byte)0,
                            Id = value.PublicId,
                        })
                    .WhereSource(Predicate(profile)));
            }

            graph.Edges<CurrentEdge>(source => source
                .HasGraphKey(
                    scope,
                    value => new
                    {
                        value.Tenant,
                        value.Graph,
                    })
                .HasSource(
                    key,
                    value => new
                    {
                        Kind = (byte)0,
                        Id = value.From,
                    })
                .HasTarget(
                    key,
                    value => new
                    {
                        Kind = (byte)0,
                        Id = value.To,
                    }));
        });
    }

    private static Expression<Func<CurrentRow, bool>> Predicate(
        string profile
    )
    {
        // WHY: The stable predicate must retain its captured EF parameter instead of becoming a query literal.
        // ReSharper disable once ConvertToConstant.Local
        var minimum = 102L;

        return profile switch
        {
            "random" => value => value.Enabled && EF.Functions.Random() >= 0,
            "utc" => value => value.Enabled && DateTime.UtcNow > DateTime.MinValue,
            "local" => value => value.Enabled && DateTime.Now > DateTime.MinValue,
            "today" => value => value.Enabled && DateTime.Today > DateTime.MinValue,
            "offset-utc" => value => value.Enabled && DateTimeOffset.UtcNow > DateTimeOffset.MinValue,
            "offset-local" => value => value.Enabled && DateTimeOffset.Now > DateTimeOffset.MinValue,
            "stable" => value => value.Enabled && value.StorageId >= minimum && EF.Functions.Like(value.Payload!, "%"),
            _ => value => value.Enabled,
        };
    }

    private static bool IsProtectedScalar(
        DbCommand command
    ) => command.CommandText.Contains("CurrentNodes", StringComparison.Ordinal)
        && command.CommandText.Contains("LOCK IN SHARE MODE", StringComparison.Ordinal);

    /// <summary>Fails the real successor model decoder after a successful first native page.</summary>
    private sealed class SuccessorMaterialization
    {
        internal bool ThrowNext { get; set; }
        internal int Calls { get; private set; }
        internal Exception Failure { get; } = new InvalidOperationException("The successor model decoder failed.");

        internal string Decode(
            string value
        )
        {
            Calls++;

            if (ThrowNext)
            {
                ThrowNext = false;

                throw Failure;
            }

            return value;
        }
    }

    /// <summary>Fails native scalar execution after its owned row and cursor reservations exist.</summary>
    private sealed class ScalarReadFailure : DbCommandInterceptor
    {
        internal bool Armed { get; set; }
        internal Exception Failure { get; } = new InvalidOperationException("The scalar command failed.");
        internal int Attempts { get; private set; }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed && IsProtectedScalar(command))
            {
                Attempts++;

                throw Failure;
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Pauses only after native execution returned the real scalar reader to EF interception.</summary>
    private sealed class ScalarReaderBarrier : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task Reached => _reached.Task;
        internal DbDataReader? Reader { get; private set; }
        internal bool OrdinarySource { get; private set; }
        internal void Release() => _released.TrySetResult();

        /// <inheritdoc />
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (eventData.CommandSource is CommandSource.LinqQuery
                && IsProtectedScalar(command))
            {
                Reader = result;
                OrdinarySource = true;
                _reached.TrySetResult();

                // WHY: The test releases this gate in finally even after canceling the operation.
                // Return the real reader so EF owns and closes it on the interrupted materialization path.
                await _released.Task;
            }

            return result;
        }
    }

    /// <summary>Declares a complete graph scope without public technical surrogates.</summary>
    public readonly record struct CurrentScopeKey(
        long Tenant,
        long Graph
    );

    /// <summary>Includes an immutable virtual kind before the actual native identifier.</summary>
    public readonly record struct CurrentNodeKey(
        byte Kind,
        Guid Id
    );

    /// <summary>Provides the typed facade for the actual local fixture graph.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CurrentGraph : GraphAccess<CurrentScopeKey, CurrentNodeKey>;

    /// <summary>Defines physical scope rows.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CurrentScope
    {
        /// <summary>Gets or sets the tenant coordinate.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the local graph coordinate.</summary>
        public long Graph { get; set; }
    }

    /// <summary>Keeps payload outside the native address index for actual clustered-lock oracles.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public class CurrentRow : INativeHostEntity
    {
        /// <summary>Records actual Host construction independently of scalar projection.</summary>
        public CurrentRow()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the tenant coordinate.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the local graph coordinate.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets the physical locator within the scope.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets an explicitly selected unsigned 32-bit native locator.</summary>
        public uint UIntId { get; set; }

        /// <summary>Gets or sets an explicitly selected unsigned 64-bit native locator.</summary>
        public ulong ULongId { get; set; }

        /// <summary>Gets or sets the native identifier after the virtual kind coordinate.</summary>
        public Guid PublicId { get; set; }

        /// <summary>Gets or sets source participation.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets the ordinary global soft-delete filter value.</summary>
        public bool Deleted { get; set; }

        /// <summary>Gets or sets unindexed payload for current-row and lock oracles.</summary>
        public string? Payload { get; set; }
    }

    /// <summary>Supplies a real selected TPH leaf with another scalar payload.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CurrentLeaf : CurrentRow
    {
        /// <summary>Gets or sets another unindexed scalar belonging to the actual selected TPH leaf.</summary>
        public string? Note { get; set; }
    }

    /// <summary>Supplies an excluded sibling discriminator without a source predicate substitute.</summary>
    public sealed class CurrentSibling : CurrentRow;

    /// <summary>Maps actual endpoint roles without imposing graph interfaces on host rows.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CurrentEdge
    {
        /// <summary>Gets or sets the tenant coordinate.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the local graph coordinate.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets the complete physical original locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the mapped source coordinate.</summary>
        public Guid From { get; set; }

        /// <summary>Gets or sets the mapped target coordinate.</summary>
        public Guid To { get; set; }
    }

    /// <summary>Provides an actual nontransactional table outside the configured graph source population.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class EngineProbe
    {
        /// <summary>Gets or sets the unrelated physical identity.</summary>
        public long Id { get; set; }
    }
}
