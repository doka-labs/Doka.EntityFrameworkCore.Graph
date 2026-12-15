namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks batched direct publication against stored string identities under a native collation.</summary>
public sealed partial class GraphDirectHostBatchTests
{
    private static readonly GraphData<string> s_payload = new("direct.batch.payload");
    private readonly GraphDatabaseFixture _fixture;

    private readonly ITestOutputHelper _output;

    public GraphDirectHostBatchTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Gets the selected native targets.</summary>
    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

    /// <summary>Gets the boundary and scale cases for the stored-effect layout.</summary>
    public static TheoryData<string, int, bool> DirectSizes => Sizes();

    /// <summary>Gets the boundary and scale cases for the retained adjacency layout.</summary>
    public static TheoryData<string, int, bool> RetainedSizes => Sizes();

    /// <summary>Exercises the compact facts with both recursion and an iterative fallback.</summary>
    public static TheoryData<string, bool> SnapshotTargets
    {
        get
        {
            var targets = new TheoryData<string, bool>();

            foreach (var target in MariaDbTarget.Selected())
            {
                targets.Add(target.Alias, false);

                if (target.IsMariaDb)
                {
                    targets.Add(target.Alias, true);
                }
            }

            return targets;
        }
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_MultiplePages_PublishesPrincipalSpellingsWithBoundedReads(
        string target
    )
    {
        // Arrange
        const int count = 129;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await PrepareAsync(host, count, cancellationToken);
        AddLinks(host, count, false);
        using var observation = database.Probe.Observe();

        // Act
        var changes = await PublishAsync(host, cancellationToken);

        // Assert
        AssertPublishedLinks(changes, count, false);
        AssertBoundedPages(database, count, 128, false);
        AssertSharedPhysicalProofs(database);
    }

    [Theory(SkipTestWithoutData = true, Explicit = true)]
    [MemberData(nameof(DirectSizes))]
    public async Task ExecuteAsync_DirectBoundariesAndScale_ReadsBoundedPages(
        string target,
        int count,
        bool varying
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await PrepareAsync(host, count, cancellationToken);
        AddLinks(host, count, varying);
        using var observation = database.Probe.Observe();

        // Act
        var changes = await PublishAsync(host, cancellationToken);

        // Assert
        AssertPublishedLinks(changes, count, varying);
        AssertBoundedPages(database, count, 128, varying);
        AssertSharedPhysicalProofs(database);
    }

    [Theory(SkipTestWithoutData = true, Explicit = true)]
    [MemberData(nameof(RetainedSizes))]
    public async Task ExecuteAsync_RetainedBoundariesAndScale_ReadsBoundedPages(
        string target,
        int count,
        bool varying
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, true);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await PrepareAsync(host, count, cancellationToken, true);
        AddLinks(host, count, varying);
        using var observation = database.Probe.Observe();

        // Act
        var changes = await PublishAsync(host, cancellationToken);

        // Assert
        AssertPublishedLinks(changes, count, varying);

        // WHY: A homogeneous retained page compares one shared source, so twice as many rows fit.
        AssertBoundedPages(
            database,
            count,
            varying
                ? 128
                : 256,
            varying);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SnapshotTargets))]
    public async Task ExecuteAsync_ClosingCycleWithCaseVariants_ReportsCanonicalPositivePairs(
        string target,
        bool restricted
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await PrepareAsync(host, 4, cancellationToken);
        host.Add(
            new Link
            {
                Source = "member1",
                Target = "member0",
            });

        host.Add(
            new Link
            {
                Source = "member2",
                Target = "member3",
            });

        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        host.Add(
            new Link
            {
                Source = "MEMBER0",
                Target = "member1",
            });

        if (restricted)
        {
            await host.Database.ExecuteSqlRawAsync("SET SESSION max_recursive_iterations = 1", cancellationToken);
        }

        var writer = host
            .Graph<Membership>()
            .InGraph("inventory")
            .Structural()
            .Mutations();

        var request = writer
            .ReachabilityDelta()
            .Structural()
            .IncludingCyclicSelfPairs();

        List<GraphReachabilityChange<string, string>> added = [];
        List<GraphReachabilityChange<string, string>> removed = [];
        using var observation = database.Probe.Observe();

        // Act
        await writer
            .WithReachabilityDelta(request)
            .ExecuteAsync(
                async (_, writeToken) => { await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, writeToken); },
                async (effects, readToken) =>
                {
                    added = await effects.Reachability!.Added.ToListAsync(readToken);
                    removed = await effects.Reachability.Removed.ToListAsync(readToken);
                },
                cancellationToken);

        // Assert
        Assert.Empty(removed);
        Assert.Equal(
            [("Member0", "Member0"), ("Member0", "Member1"), ("Member1", "Member1")],
            added
                .Select(change => (change.Source.Key, change.Target.Key))
                .Order());

        var mariaDb = MariaDbTarget.Resolve(target)
            .IsMariaDb;

        AssertCyclicDeltaCommands(database.Probe.Commands, mariaDb, restricted);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static void AssertCyclicDeltaCommands(
        IReadOnlyList<NativeCommandObservation> commands,
        bool mariaDb,
        bool restricted
    )
    {
        // WHY: The initial facts must survive the callback. Only that side needs a physical
        // copy because the final endpoints remain locked through publication.
        const string projection = " (`O0`, `K0`, `Broken`) SELECT ";
        var compact = Assert.Single(commands, command => command.Sql.Contains(projection, StringComparison.Ordinal));

        Assert.Equal(
            compact.Sql.IndexOf(projection, StringComparison.Ordinal),
            compact.Sql.LastIndexOf(projection, StringComparison.Ordinal));

        Assert.Contains("INSERT INTO ", compact.Sql, StringComparison.Ordinal);

        if (mariaDb)
        {
            // WHY: The copy and its integrity check share a command. Inspect the inner
            // statement so a second copy cannot hide inside the compound statement.
            Assert.StartsWith("BEGIN NOT ATOMIC", compact.Sql, StringComparison.Ordinal);
            Assert.Contains("dg_warnings = @@warning_count", compact.Sql, StringComparison.Ordinal);
            Assert.Contains("NOT EXISTS", compact.Sql, StringComparison.Ordinal);
        }
        else
        {
            Assert.StartsWith("INSERT INTO ", compact.Sql, StringComparison.Ordinal);
        }

        Assert.Contains(
            commands,
            command => command.Sql.Contains("PRIMARY KEY (`O0`, `K0`)", StringComparison.Ordinal)
                && command.Sql.Contains("`Broken`", StringComparison.Ordinal));

        Assert.Contains(
            commands,
            command => command.Sql.Contains("AS dg_final WHERE O0 IS NULL", StringComparison.Ordinal)
                && command.Sql.Contains("LOCK IN SHARE MODE", StringComparison.Ordinal));

        Assert.Equal(
            mariaDb
                ? 1
                : 0,
            commands.Count(command => command.Sql.Contains(
                "other.O0 = candidate.O0 AND other.K0 = candidate.K0",
                StringComparison.Ordinal)));

        Assert.Equal(
            mariaDb && !restricted
                ? 1
                : 0,
            commands.Count(command => command.Sql.Contains("WITH RECURSIVE dg_sources", StringComparison.Ordinal)
                && command.Sql.Contains("STRAIGHT_JOIN (SELECT", StringComparison.Ordinal)
                && command.Sql.Contains("FROM dg_old", StringComparison.Ordinal)
                && command.Sql.Contains("FROM dg_new", StringComparison.Ordinal)
                && command.Sql.Contains("STRAIGHT_JOIN `", StringComparison.Ordinal)
                && command.Sql.Contains("HAVING COUNT(*) = 1", StringComparison.Ordinal)));

        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains("WITH RECURSIVE dg_snapshot", StringComparison.Ordinal));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_MissingDestination_RejectsBeforeInvokingTheWriter(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await PrepareAsync(host, 2, cancellationToken);
        await host.Database.ExecuteSqlRawAsync("SET SESSION foreign_key_checks = 0", cancellationToken);
        try
        {
            // WHY: Replacing missing targets with one shared sentinel would raise a duplicate-key
            // error before the graph can report its ordered endpoint integrity failure.
            await host.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO `Link` (`Inventory`, `Source`, `Target`, `Payload`)
                VALUES ('inventory', 'member0', 'absent', 'original'),
                       ('inventory', 'member0', 'missing', 'original')
                """,
                cancellationToken);
        }
        finally
        {
            // WHY: Restore constraint checks even when the injected setup is canceled.
            await host.Database.ExecuteSqlRawAsync("SET SESSION foreign_key_checks = 1", CancellationToken.None);
        }

        var writer = host
            .Graph<Membership>()
            .InGraph("inventory")
            .Structural()
            .Mutations();

        var request = writer
            .ReachabilityDelta()
            .Structural();

        var started = false;

        // Act
        var failure = await Record.ExceptionAsync(async () => await writer
            .WithReachabilityDelta(request)
            .ExecuteAsync(
                (_, _) =>
                {
                    started = true;

                    return Task.CompletedTask;
                },
                static (_, _) => Task.CompletedTask,
                cancellationToken));

        // Assert
        Assert.False(started);
        Assert.Equal(
            GraphQueryFailureReason.EndpointIntegrityViolation,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_UntrackedDeletion_IncludesPredecessorsOutsideTheSave(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await PrepareAsync(host, 5, cancellationToken);
        host.Add(
            new Link
            {
                Source = "member0",
                Target = "member1",
            });

        host.Add(
            new Link
            {
                Source = "member1",
                Target = "member2",
            });

        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        host.Add(
            new Link
            {
                Source = "member3",
                Target = "member4",
            });

        var writer = host
            .Graph<Membership>()
            .InGraph("inventory")
            .Structural()
            .Mutations();

        var request = writer
            .ReachabilityDelta()
            .Structural();

        List<GraphReachabilityChange<string, string>> added = [];
        List<GraphReachabilityChange<string, string>> removed = [];

        // Act
        await writer
            .WithReachabilityDelta(request)
            .ExecuteAsync(
                async (_, writeCancellationToken) =>
                {
                    await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, writeCancellationToken);

                    // WHY: This separate component has no change-tracker entry or direct Save receipt.
                    await host
                        .Set<Link>()
                        .Where(link => link.Inventory == "inventory" && link.Source == "member1")
                        .ExecuteDeleteAsync(writeCancellationToken);
                },
                async (effects, readCancellationToken) =>
                {
                    removed = await effects.Reachability!.Removed.ToListAsync(readCancellationToken);
                    added = await effects.Reachability.Added.ToListAsync(readCancellationToken);
                },
                cancellationToken);

        // Assert
        Assert.Equal([("Member3", "Member4")], added.Select(change => (change.Source.Key, change.Target.Key)));
        Assert.Equal(
            [("Member0", "Member2"), ("Member1", "Member2")],
            removed
                .Select(change => (change.Source.Key, change.Target.Key))
                .Order());
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_MixedChangesWithoutSelfPairs_SeparatesBothDirections(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await PrepareAsync(host, 4, cancellationToken);
        host.Add(
            new Link
            {
                Source = "member0",
                Target = "member1",
            });

        host.Add(
            new Link
            {
                Source = "member1",
                Target = "member2",
            });

        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        host.Remove(
            new Link
            {
                Source = "member1",
                Target = "member2",
            });

        host.Add(
            new Link
            {
                Source = "member1",
                Target = "member0",
            });

        var writer = host
            .Graph<Membership>()
            .InGraph("inventory")
            .Structural()
            .Mutations();

        var request = writer
            .ReachabilityDelta()
            .Structural();

        List<GraphReachabilityChange<string, string>> added = [];
        List<GraphReachabilityChange<string, string>> removed = [];

        // Act
        await writer
            .WithReachabilityDelta(request)
            .ExecuteAsync(
                async (_, writeToken) => { await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, writeToken); },
                async (effects, readToken) =>
                {
                    removed = await effects.Reachability!.Removed.ToListAsync(readToken);
                    added = await effects.Reachability.Added.ToListAsync(readToken);
                },
                cancellationToken);

        // Assert
        Assert.Equal([("Member1", "Member0")], added.Select(change => (change.Source.Key, change.Target.Key)));
        Assert.Equal(
            [("Member0", "Member2"), ("Member1", "Member2")],
            removed
                .Select(change => (change.Source.Key, change.Target.Key))
                .Order());
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_OneDeletedEdge_PublishesBothOriginalPrincipalSpellings(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await PrepareAsync(host, 2, cancellationToken);
        host.Add(
            new Link
            {
                Source = "member0",
                Target = "member1",
            });

        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        host.Remove(
            new Link
            {
                Source = "MEMBER0",
                Target = "MEMBER1",
            });

        using var observation = database.Probe.Observe();

        // Act
        var changes = await PublishAsync(host, cancellationToken);

        // Assert
        var change = Assert.Single(changes);
        Assert.Equal(GraphDirectEdgeChangeKind.Removed, change.Kind);
        Assert.Equal("Member0", change.Edge.Source);
        Assert.Equal("Member1", change.Edge.Target);
        Assert.Single(
            database.Probe.Commands,
            command => command.Sql.StartsWith("SELECT q.i,", StringComparison.Ordinal));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_SecondInstanceInBatch_ProtectsBothAndPublishesOnlyRequestedEdges(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await PrepareAsync(host, 2, cancellationToken);
        host.Add(new Inventory { Id = "other" });
        host.Add(
            new Member
            {
                Inventory = "other",
                Id = "Member0",
            });

        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        host.Add(new Link { Target = "member1" });
        host.Add(
            new Link
            {
                Inventory = "other",
                Target = "member0",
            });

        using var observation = database.Probe.Observe();

        // Act
        var changes = await PublishAsync(host, cancellationToken);
        var stored = await host
            .Set<Link>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(2, stored);
        Assert.Equal(
            "Member1",
            Assert.Single(changes)
                .Edge.Target);

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith("SELECT q.i,", StringComparison.Ordinal));
    }

    private static void AssertPublishedLinks(
        List<GraphDirectEdgeChange<string, string, SimpleEdgeKey<string>>> changes,
        int count,
        bool varying
    )
    {
        Assert.Equal(count, changes.Count);
        Assert.All(changes, change => Assert.Equal(GraphDirectEdgeChangeKind.Added, change.Kind));
        Assert.All(changes, change => Assert.Equal(0, change.OperationIndex));
        Assert.Equal(
            Enumerable
                .Range(0, count)
                .Select(index => (Source: varying
                    ? Key((index + 1) % count)
                    : "Member0", Target: Key(index)))
                .OrderBy(pair => pair.Target, StringComparer.Ordinal),
            changes
                .Select(change => (change.Edge.Source, change.Edge.Target))
                .OrderBy(pair => pair.Target, StringComparer.Ordinal));
    }

    private void AssertBoundedPages(
        NativeDatabase database,
        int count,
        int capacity,
        bool varying
    )
    {
        var commands = database.Probe.Commands;
        var writes = commands
            .Where(IsDirectInsert)
            .ToArray();

        // WHY: Only endpoint values can vary per row. The sequence is generated by Graph, and
        // graph, operation, kind and default fields must remain shared across a homogeneous page.
        var fullPages = varying
            ? count / 128
            : count / 256;

        var tail = varying
            ? count % 128
            : count % 256;

        Assert.Equal(fullPages + (tail + 127) / 128, writes.Length);
        Assert.All(writes, write => Assert.True(write.Parameters.Count <= 256 + 6));

        var reads = commands
            .Where(command => command.Sql.StartsWith("SELECT", StringComparison.Ordinal))
            .ToArray();

        var pages = reads.Count(command => command.Sql.StartsWith("SELECT q.i,", StringComparison.Ordinal));
        _output.WriteLine($"edges={count} capacity={capacity} varying={varying} reads={reads.Length} pages={pages}");

        Assert.Equal((count + capacity - 1) / capacity, pages);
        Assert.Equal(
            pages,
            reads.Count(command => command.Sql.StartsWith("SELECT q.i,", StringComparison.Ordinal)
                && command.Sql.Contains("AS (VALUES ", StringComparison.Ordinal)
                && !command.Sql.Contains("UNION ALL", StringComparison.Ordinal)));

        Assert.True(reads.Length < 100 + 6 * ((count + 63) / 64));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A Host child must reuse the group's completed physical ranges and column proofs.</summary>
    /// <remarks>Point checks for the actual persisted values remain separate.</remarks>
    private static void AssertSharedPhysicalProofs(
        NativeDatabase database
    )
    {
        var reads = database
            .Probe
            .Commands
            .Where(command => command.Sql.StartsWith("SELECT", StringComparison.Ordinal))
            .ToArray();

        Assert.Equal(
            3,
            reads.Count(command => command.Sql.StartsWith(
                "SELECT r.positionId, c.COLUMN_TYPE",
                StringComparison.Ordinal)));

        var range = database.Target.IsMariaDb
            ? "SELECT COUNT(*) FROM "
            : "SELECT 1 FROM ";

        Assert.Equal(
            3,
            reads.Count(command => command.Sql.StartsWith(range, StringComparison.Ordinal)
                && command.Sql.Contains("FOR UPDATE", StringComparison.Ordinal)
                && command.Sql.Contains("@guard0", StringComparison.Ordinal)
                && !command.Sql.Contains("@guard1", StringComparison.Ordinal)));
    }

    private static TheoryData<string, int, bool> Sizes()
    {
        var result = new TheoryData<string, int, bool>();
        int[] sizes = [1, 50, 127, 128, 129, 255, 256, 257, 500, 2000];

        foreach (var target in MariaDbTarget.Selected())
        {
            foreach (var count in sizes)
            {
                result.Add(target.Alias, count, false);
                result.Add(target.Alias, count, true);
            }
        }

        return result;
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_MissingEndpointInSecondPage_RollsBackTheEntireSave(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await PrepareAsync(host, 128, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => SaveAsync(host, 129, cancellationToken));
        var stored = await host
            .Set<Link>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.IsType<DbUpdateException>(failure);
        Assert.Equal(0, stored);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_TriggerChangesWrittenValue_RejectsSaveAndRollsBack(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await host.Database.ExecuteSqlRawAsync(
            """
            CREATE TRIGGER `ChangeLink` BEFORE INSERT ON `Link` FOR EACH ROW
            SET NEW.`Payload` = IF(NEW.`Target` = 'member1', 'changed', NEW.`Payload`)
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await PrepareAsync(host, 2, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => SaveAsync(host, 2, cancellationToken));
        var stored = await host
            .Set<Link>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(0, stored);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private Task<NativeDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken,
        bool adjacency = false
    ) => _fixture.CreateDatabaseAsync(
        target,
        model => Configure(model, adjacency),
        hostFilters: false,
        accessRuleFilter: false,
        cancellationToken: cancellationToken);

    private static string Key(
        int index
    ) => "Member" + index.ToString(CultureInfo.InvariantCulture);

    private static async Task PrepareAsync(
        NativeContext host,
        int count,
        CancellationToken cancellationToken,
        bool adjacency = false
    )
    {
        if (adjacency)
        {
            await host.Database.ExecuteSqlRawAsync(
                "INSERT INTO `Inventory` (`Id`) VALUES ('inventory')",
                cancellationToken);

            var keys = Enumerable
                .Range(0, count)
                .Select(Key)
                .ToArray();

            var slots = string.Join(
                ", ",
                Enumerable
                    .Range(0, count)
                    .Select(index => "('inventory', {" + index.ToString(CultureInfo.InvariantCulture) + "})"));

            var seed = $$"""INSERT INTO `Member` (`Inventory`, `Id`) VALUES {{slots}}""";
            await host.Database.ExecuteSqlRawAsync(seed, keys, cancellationToken);
            await host
                .Graph<Membership>()
                .InGraph("inventory")
                .Structural()
                .RebuildAsync(cancellationToken);

            return;
        }

        host.Add(new Inventory { Id = "inventory" });
        host.AddRange(
            Enumerable
                .Range(0, count)
                .Select(index => new Member { Id = Key(index) }));

        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
    }

    private static Task<List<GraphDirectEdgeChange<string, string, SimpleEdgeKey<string>>>> SaveAsync(
        NativeContext host,
        int count,
        CancellationToken cancellationToken,
        bool varying = false
    )
    {
        AddLinks(host, count, varying);

        return PublishAsync(host, cancellationToken);
    }

    private static void AddLinks(
        NativeContext host,
        int count,
        bool varying
    ) => host.AddRange(
        Enumerable
            .Range(0, count)
            .Select(index => new Link
            {
                Source = varying
                    ? Key((index + 1) % count)
                        .ToLowerInvariant()
                    : "member0",
                Target = Key(index)
                    .ToLowerInvariant(),
            }));

    private static async Task<List<GraphDirectEdgeChange<string, string, SimpleEdgeKey<string>>>> PublishAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        List<GraphDirectEdgeChange<string, string, SimpleEdgeKey<string>>> changes = [];

        await host
            .Graph<Membership>()
            .InGraph("inventory")
            .Structural()
            .Mutations()
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, saveCancellationToken) =>
                {
                    await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, saveCancellationToken);
                },
                async (effects, readCancellationToken)
                    => changes = await effects.DirectEdges!.ToListAsync(readCancellationToken),
                cancellationToken);

        return changes;
    }

    private static void Configure(
        ModelBuilder model,
        bool adjacency
    )
    {
        model
            .Entity<Inventory>()
            .UseStorageEngine("InnoDB");

        model
            .Entity<Member>()
            .UseStorageEngine("InnoDB");

        model
            .Entity<Link>()
            .UseStorageEngine("InnoDB");

        model
            .Entity<Inventory>()
            .HasKey(row => row.Id);

        model
            .Entity<Member>()
            .HasKey(row => new
            {
                row.Inventory,
                row.Id,
            });

        model
            .Entity<Link>()
            .HasKey(row => new
            {
                row.Inventory,
                row.Source,
                row.Target,
            });

        foreach (var entity in model.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties())
            {
                property.SetMaxLength(64);
                property.SetCollation("utf8mb4_unicode_ci");
            }
        }

        model.HasGraph<Membership>(graph =>
        {
            graph
                .HasIdentity("test.direct.batch")
                .IsDirected()
                .AllowSelfEdges();

            if (adjacency)
            {
                graph.Adjacency(storage => storage.ToTables("DirectHostBatch_"));
            }

            graph.Instances<Inventory>(role => role.HasGraphKey(row => row.Id));
            graph.Nodes<Member>(role => role
                .HasGraphKey(row => row.Inventory)
                .HasNodeKey(row => row.Id));

            graph.Edges<Link>(role =>
            {
                role
                    .HasGraphKey(row => row.Inventory)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target);

                if (!adjacency)
                {
                    // WHY: Only graph-selected writes belong to the stored-effect proof. The retained
                    // layout intentionally exercises the plain structural set-population contract.
                    role.HasData(s_payload, data => data.Value(row => row.Payload));
                }
            });
        });
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Membership : GraphAccess<string, string>;

    private sealed class Inventory
    {
        public required string Id { get; init; }
    }

    private sealed class Member
    {
        // WHY: EF derives the Inventory table and column from these names, which the raw test SQL uses.
        // ReSharper disable once MemberHidesStaticFromOuterClass
        public string Inventory { get; init; } = "inventory";
        public required string Id { get; init; }
    }

    private sealed class Link
    {
        // WHY: EF derives the Inventory table and column from these names, which the raw test SQL uses.
        // ReSharper disable once MemberHidesStaticFromOuterClass
        public string Inventory { get; init; } = "inventory";
        public string Source { get; init; } = "member0";
        public required string Target { get; init; }
        public string Payload { get; init; } = "original";
    }
}
