namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies journal admission, native write isolation and exact transaction-local deltas.</summary>
public sealed partial class GraphJournalTests
{
    private static readonly MySqlGraphJournalDefinition s_definition = new(
        "Inventory",
        "Id",
        "Member",
        "Inventory",
        "Id",
        "Link",
        "Inventory",
        "Source",
        "Target");

    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses the shared server with an isolated database per test case.</summary>
    public GraphJournalTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets the selected servers that support journal installation.</summary>
    public static TheoryData<string> Targets => new(
        MariaDbTarget
            .Selected()
            .Select(target => target.Alias));

    /// <summary>Gets the servers with anonymous compound statements and unversioned journal installations.</summary>
    public static TheoryData<string> MariaDbTargets
    {
        get
        {
            var targets = new TheoryData<string>();

            foreach (var target in MariaDbTarget.Selected())
            {
                if (target.IsMariaDb)
                {
                    targets.Add(target.Alias);
                }
            }

            return targets;
        }
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_MissingJournalTables_UsesFullCaptureBeforeCallback(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateUnmappedAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        host.EnableGraphJournal(Definition(host));
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var result = new Result();
        using var observation = database.Probe.Observe();

        // Act
        await Capture(host)
            .RemoveEdgeAsync("b", "c", result.ReadAsync, cancellationToken);

        // Assert
        Assert.Equal([("A", "C"), ("B", "C")], result.Removed);
        Assert.Empty(result.Added);
        Assert.Equal(1, result.Direct);
        if (database.Target.IsMariaDb)
        {
            var inventory = Assert.Single(
                database.Probe.Commands,
                command => command.Sql.Contains(
                    "IN (@instanceTable, @nodeTable, @edgeTable)",
                    StringComparison.Ordinal));

            Assert.Contains("WHERE 0 FOR UPDATE", inventory.Sql, StringComparison.Ordinal);
            Assert.Contains("information_schema.STATISTICS", inventory.Sql, StringComparison.Ordinal);
            Assert.Contains("information_schema.COLUMNS", inventory.Sql, StringComparison.Ordinal);
            Assert.Contains(
                database.Probe.Commands,
                command => command.Sql.StartsWith("SELECT COUNT(*) FROM `Link`", StringComparison.Ordinal)
                    && command.Sql.EndsWith("FOR UPDATE", StringComparison.Ordinal));
        }

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith("INSERT INTO doka_graph_capture", StringComparison.Ordinal));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_ClosingCycleWithHostSave_ReportsCanonicalPositivePairs(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        host.Add(
            new Link
            {
                Source = "b",
                Target = "a",
            });

        var result = new Result();
        long captures = 0;

        // Act
        await Capture(host)
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    captures = await CapturesAsync(host, writeCancellationToken);
                    await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, writeCancellationToken);
                },
                result.ReadAsync,
                cancellationToken);

        var remaining = await JournalRowsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(1, captures);
        Assert.Equal([("A", "A"), ("B", "A"), ("B", "B")], result.Added);
        Assert.Empty(result.Removed);
        Assert.Equal(1, result.Direct);
        Assert.Equal(0, remaining);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_UntrackedDeletionBesideSave_IncludesBothComponents(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        host.Add(
            new Link
            {
                Source = "e",
                Target = "f",
            });

        var result = new Result();
        long captures = 0;

        // Act
        await Capture(host)
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    captures = await CapturesAsync(host, writeCancellationToken);
                    await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, writeCancellationToken);

                    // WHY: The deletion has no tracked entry and no direct receipt from SaveChanges.
                    await host
                        .Set<Link>()
                        .Where(link => link.Source == "B")
                        .ExecuteDeleteAsync(writeCancellationToken);
                },
                result.ReadAsync,
                cancellationToken);

        // Assert
        Assert.Equal(1, captures);
        Assert.Equal([("D", "F"), ("E", "F")], result.Added);
        Assert.Equal([("A", "C"), ("B", "C")], result.Removed);
        Assert.Equal(1, result.Direct);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_ReplacedPrincipal_PreservesEachSidesCanonicalSpelling(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var result = new Result();
        long captures = 0;

        // Act
        await Capture(host)
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    captures = await CapturesAsync(host, writeCancellationToken);
                    await host
                        .Set<Link>()
                        .Where(link => link.Source == "B" || link.Target == "B")
                        .ExecuteDeleteAsync(writeCancellationToken);

                    await host
                        .Set<Member>()
                        .Where(node => node.Id == "B")
                        .ExecuteDeleteAsync(writeCancellationToken);

                    await host.Database.ExecuteSqlRawAsync(
                        "INSERT INTO `Member` (`Inventory`, `Id`) VALUES ('graph', 'b')",
                        writeCancellationToken);

                    await host.Database.ExecuteSqlRawAsync(
                        "INSERT INTO `Link` (`Inventory`, `Source`, `Target`) VALUES ('graph', 'B', 'd')",
                        writeCancellationToken);
                },
                result.ReadAsync,
                cancellationToken);

        // Assert
        Assert.Equal(1, captures);
        Assert.Equal([("b", "D"), ("b", "E")], result.Added);
        Assert.Equal([("A", "B"), ("A", "C"), ("B", "C")], result.Removed);
        Assert.Equal(0, result.Direct);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_ConsumerFailure_RollsBackOriginalsAndJournalTogether(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var original = new InvalidOperationException("Consumer rejected the borrowed changes.");
        long captures = 0;

        // Act
        var failure = await Record.ExceptionAsync(async () => await Capture(host)
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    captures = await CapturesAsync(host, writeCancellationToken);
                    await host
                        .Set<Link>()
                        .Where(link => link.Source == "B")
                        .ExecuteDeleteAsync(writeCancellationToken);
                },
                (_, _) => throw original,
                cancellationToken));

        var remaining = await JournalRowsAsync(host, cancellationToken);
        var edges = await host
            .Set<Link>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Same(original, failure);
        Assert.Equal(1, captures);
        Assert.Equal(0, remaining);
        Assert.Equal(3, edges);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task AddEdgeAsync_ControlledCycle_ReportsOnlyNewPositivePairs(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var result = new Result();
        using var observation = database.Probe.Observe();

        // Act
        var receipt = await Capture(host)
            .AddEdgeAsync("b", "a", result.ReadAsync, cancellationToken);

        // Assert
        Assert.Equal("B", receipt.Edge.Source);
        Assert.Equal("A", receipt.Edge.Target);
        AssertCaptured(database);
        Assert.Equal([("A", "A"), ("B", "A"), ("B", "B")], result.Added);
        Assert.Empty(result.Removed);
        Assert.Equal(1, result.Direct);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task AddEdgeAsync_ExistingNativeAlias_ReturnsPrincipalSpellingWithoutExpansion(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var result = new Result();
        using var observation = database.Probe.Observe();

        // Act
        var receipt = await Capture(host)
            .AddEdgeAsync("a", "B", result.ReadAsync, cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.AlreadyPresent, receipt.Outcome);
        Assert.Equal("A", receipt.Edge.Source);
        Assert.Equal("B", receipt.Edge.Target);
        Assert.Empty(result.Added);
        Assert.Empty(result.Removed);
        Assert.Equal(0, result.Direct);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains("w.depth", StringComparison.Ordinal));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task AddEdgeAsync_SelfEdgeWithNativeAliases_PreservesPositiveSelfPair(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var result = new Result();
        using var observation = database.Probe.Observe();

        // Act
        var receipt = await Capture(host)
            .AddEdgeAsync("f", "F", result.ReadAsync, cancellationToken);

        // Assert
        AssertCaptured(database);
        Assert.Equal(GraphAddOutcome.Added, receipt.Outcome);
        Assert.Equal("F", receipt.Edge.Source);
        Assert.Equal("F", receipt.Edge.Target);
        Assert.Equal([("F", "F")], result.Added);
        Assert.Empty(result.Removed);
        Assert.Equal(1, result.Direct);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task RemoveEdgeAsync_ControlledDeletion_ReportsAffectedPredecessors(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var result = new Result();
        using var observation = database.Probe.Observe();

        // Act
        await Capture(host)
            .RemoveEdgeAsync("b", "c", result.ReadAsync, cancellationToken);

        // Assert
        AssertCaptured(database);
        Assert.Equal([("A", "C"), ("B", "C")], result.Removed);
        Assert.Empty(result.Added);
        Assert.Equal(1, result.Direct);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_UnregisteredConcurrentDeletion_WaitsOnInstanceUntilHostRollback(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var writer = database.CreateContext();
        await using var observer = GraphPairGuardConcurrencyTests.Observer(database);
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(observer, WriterSnapshotProfile.Default, cancellationToken);
        await using var holding = await host.Database.BeginTransactionAsync(cancellationToken);
        await using var writing = await writer.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();
        var holder = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var waiter = ((MySqlConnection)writer.Database.GetDbConnection()).ServerThread;
        Task<int>? pending = null;
        Exception? failure = null;
        WriterLockWaitObservation? blocked = null;
        long captures = 0;

        // Act
        try
        {
            await Capture(host)
                .ExecuteAsync(
                    async (_, writeCancellationToken) => captures = await CapturesAsync(host, writeCancellationToken),
                    static (_, _) => Task.CompletedTask,
                    cancellationToken);

            // WHY: Deleting a separate component bypasses endpoint FK insertion checks. The journal
            // trigger must still coordinate the unregistered writer after the group has returned.
            pending = writer.Database.ExecuteSqlRawAsync(
                "DELETE FROM `Link` WHERE `Inventory`='graph' AND `Source`='D' AND `Target`='E'",
                cancellationToken);

            blocked = await WriterReadBasisFixture.WaitForLockAsync(
                observer,
                pending,
                waiter,
                holder,
                cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(
            await GraphPairGuardConcurrencyTests.FinishWaitAsync(holding, writing, pending, failure));

        // Assert
        Assert.Equal(1, captures);
        AssertAnchorBeforeLocalLocks(database);
        Assert.Contains(
            "Inventory",
            Assert.IsType<WriterLockWaitObservation>(blocked)
                .Blocking.Table,
            StringComparison.Ordinal);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task AddEdgeAsync_OlderRepeatableReadView_UsesPredecessorsCommittedBeforeTheAnchor(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var outsider = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(host, false, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // WHY: The first ordinary read establishes an older view. A current graph read must
        // include the separately committed bridge even while another ordinary read cannot.
        var initial = await host
            .Set<Link>()
            .CountAsync(cancellationToken);

        await outsider.Database.ExecuteSqlRawAsync(
            "INSERT INTO `Link` (`Inventory`, `Source`, `Target`) VALUES ('graph', 'c', 'd')",
            cancellationToken);

        var snapshot = await host
            .Set<Link>()
            .CountAsync(cancellationToken);

        var result = new Result();
        using var observation = database.Probe.Observe();

        // Act
        await Capture(host)
            .AddEdgeAsync("e", "f", result.ReadAsync, cancellationToken);

        // Assert
        Assert.Equal(3, initial);
        Assert.Equal(initial, snapshot);
        AssertCaptured(database);
        Assert.Equal([("A", "F"), ("B", "F"), ("C", "F"), ("D", "F"), ("E", "F")], result.Added);
        Assert.Empty(result.Removed);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_DeleteThenReinsertEquivalentPair_ReportsNoNetChange(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var result = new Result();
        long captures = 0;

        // Act
        await Capture(host)
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    captures = await CapturesAsync(host, writeCancellationToken);
                    await host
                        .Set<Link>()
                        .Where(link => link.Source == "B")
                        .ExecuteDeleteAsync(writeCancellationToken);

                    await host.Database.ExecuteSqlRawAsync(
                        "INSERT INTO `Link` (`Inventory`, `Source`, `Target`) VALUES ('graph', 'B', 'C')",
                        writeCancellationToken);
                },
                result.ReadAsync,
                cancellationToken);

        // Assert
        Assert.Equal(1, captures);
        Assert.Empty(result.Removed);
        Assert.Empty(result.Added);
        Assert.Equal(0, result.Direct);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_PayloadOnlyUpdate_SkipsReachabilityExpansion(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var result = new Result();
        long captures = 0;
        using var observation = database.Probe.Observe();

        // Act
        await Capture(host)
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    captures = await CapturesAsync(host, writeCancellationToken);
                    await host.Database.ExecuteSqlRawAsync(
                        "UPDATE `Link` SET `Note` = 'changed' WHERE `Source` = 'b'",
                        writeCancellationToken);
                },
                result.ReadAsync,
                cancellationToken);

        var stored = await host
            .Set<Link>()
            .CountAsync(link => link.Note == "changed", cancellationToken);

        // Assert
        Assert.Equal(1, captures);
        Assert.Equal(1, stored);
        Assert.Empty(result.Added);
        Assert.Empty(result.Removed);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains("w.depth", StringComparison.Ordinal));
    }

    private static GraphMutationCapture<string, string, SimpleEdgeKey<string>> Capture(
        NativeContext host
    ) => Capture(host, static delta => delta.IncludingCyclicSelfPairs());

    private static GraphMutationCapture<string, string, SimpleEdgeKey<string>> Capture(
        NativeContext host,
        Func<GraphReachabilityDeltaRequest<string, string>, GraphReachabilityDeltaRequest<string, string>> shape
    )
    {
        var writer = host
            .Graph<Membership>()
            .InGraph("graph")
            .Structural()
            .Mutations();

        var request = shape(
            writer
                .ReachabilityDelta()
                .Structural());

        return writer
            .WithReachabilityDelta(request)
            .WithDirectChanges();
    }

    private static Task<long> CapturesAsync(
        NativeContext host,
        CancellationToken cancellationToken
    ) => host
        .Database
        .SqlQueryRaw<long>("SELECT COUNT(*) AS Value FROM doka_graph_capture WHERE owner_id = CONNECTION_ID()")
        .SingleAsync(cancellationToken);

    private static Task<long> JournalRowsAsync(
        NativeContext host,
        CancellationToken cancellationToken
    ) => host
        .Database
        .SqlQueryRaw<long>(
            "SELECT (SELECT COUNT(*) FROM doka_graph_capture) + (SELECT COUNT(*) FROM doka_graph_changes) AS Value")
        .SingleAsync(cancellationToken);

    private static void AssertCaptured(
        NativeDatabase database
    )
    {
        var commands = database.Probe.Commands;
        var admission = Assert.Single(
            commands,
            command => command.Sql.Contains("doka_graph_changes j", StringComparison.Ordinal));

        // WHY: Engine and table classification share one inventory only after all three
        // physical metadata locks have been acquired by the journal admission command.
        var inventory = Assert.Single(
            commands,
            command => command.Sql.Contains(
                "TABLE_NAME IN (@instanceTable, @nodeTable, @edgeTable)",
                StringComparison.Ordinal));

        Assert.DoesNotContain(
            commands,
            command => command.Sql.StartsWith("SELECT requested.Ordinal, actual.ENGINE", StringComparison.Ordinal));

        Assert.Contains("FOR UPDATE", admission.Sql, StringComparison.Ordinal);

        // WHY: Directed self-inclusive claims have a single orientation even for aliases.
        // Native principal lookup still supplies both canonical endpoint values.
        Assert.DoesNotContain(commands, command => command.Sql.Contains("AS `first` CROSS", StringComparison.Ordinal));
        if (database.Target.IsMariaDb)
        {
            Assert.Contains("BEGIN NOT ATOMIC", admission.Sql, StringComparison.Ordinal);
            var traversal = Assert.Single(
                commands,
                command => command.Sql.Contains("w.depth", StringComparison.Ordinal));

            Assert.Contains("BEGIN NOT ATOMIC", traversal.Sql, StringComparison.Ordinal);
            Assert.Contains("SELECT dg_rows", traversal.Sql, StringComparison.Ordinal);

            // WHY: A star and a general walk have different transitions. Each transition
            // must still check its own diagnostics before another statement can replace them.
            Assert.Equal(
                traversal.Sql.Split("ROW_COUNT()")
                    .Length,
                traversal.Sql.Split("@@warning_count")
                    .Length);

            Assert.Contains("SIGNAL SQLSTATE", traversal.Sql, StringComparison.Ordinal);

            Assert.Contains("FORCE INDEX", traversal.Sql, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains(
                commands,
                command => command.Sql.Contains("w.depth", StringComparison.Ordinal)
                    && command.Sql.Contains("FORCE INDEX", StringComparison.Ordinal));

            Assert.Contains(commands, command => command.Sql == "SHOW COUNT(*) WARNINGS");
        }

        Assert.Contains(
            commands,
            command => command.Sql.StartsWith("INSERT INTO", StringComparison.Ordinal)
                && command.Sql.Contains("doka_graph_capture", StringComparison.Ordinal));

        // WHY: The inventory must cover all three roles under the same metadata locks. An extra
        // standalone catalog request on this mapping would put a round trip back on every edit.
        Assert.Contains("information_schema.STATISTICS", inventory.Sql, StringComparison.Ordinal);
        Assert.Contains("information_schema.COLUMNS", inventory.Sql, StringComparison.Ordinal);
        Assert.DoesNotContain(
            commands,
            command => command.Sql.StartsWith("SELECT r.positionId, c.COLUMN_TYPE", StringComparison.Ordinal)
                || command.Sql.StartsWith("SELECT INDEX_NAME,SEQ_IN_INDEX", StringComparison.Ordinal));
    }

    private static void AssertAnchorBeforeLocalLocks(
        NativeDatabase database
    )
    {
        var commands = database
            .Probe
            .Commands
            .Select(command => command.Sql)
            .ToList();

        var hint = database.Target.IsMariaDb
            ? "FORCE"
            : "USE";

        var anchor = commands.FindIndex(sql
            => sql.StartsWith($"SELECT COUNT(*) FROM `Inventory` {hint} INDEX", StringComparison.Ordinal)
            && sql.EndsWith("FOR UPDATE", StringComparison.Ordinal));

        Assert.True(anchor >= 0);
        foreach (var table in new[] { "Member", "Link" })
        {
            var prefix = $"SELECT 1 FROM `{table}` {hint} INDEX";
            var local = commands.FindIndex(sql => sql.StartsWith(prefix, StringComparison.Ordinal)
                && sql.EndsWith("LIMIT 1 FOR UPDATE", StringComparison.Ordinal));

            Assert.True(local > anchor, $"Expected a bounded {table} lock after the instance barrier.");
        }
    }

    private sealed class Result
    {
        internal (string, string)[] Added { get; private set; } = [];
        internal (string, string)[] Removed { get; private set; } = [];
        internal int Direct { get; private set; }

        internal async Task ReadAsync(
            GraphMutationEffects<string, string, SimpleEdgeKey<string>> effects,
            CancellationToken cancellationToken
        )
        {
            var delta = effects.Reachability!;
            var added = await delta.Added.ToListAsync(cancellationToken);
            var removed = await delta.Removed.ToListAsync(cancellationToken);
            Added = added
                .Select(change => (change.Source.Key, change.Target.Key))
                .Order()
                .ToArray();

            Removed = removed
                .Select(change => (change.Source.Key, change.Target.Key))
                .Order()
                .ToArray();

            Direct = (await effects.DirectEdges!.ToListAsync(cancellationToken)).Count;
        }
    }
}
