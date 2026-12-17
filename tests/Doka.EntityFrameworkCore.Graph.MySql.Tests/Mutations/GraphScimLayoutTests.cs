namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Holds the physical layout of the Doka.Scim membership tables to the set-based write paths.</summary>
/// <remarks>
/// The layout differs from a minimal graph model: a node key that is unique across all instances, fixed-length keys,
/// an additional foreign key out of the graph, and edge columns of type <see cref="long" />.
/// </remarks>
public sealed class GraphScimLayoutTests
{
    private const string InventoryKey = "1111111111111111111111111111111111111111111111111111111111111111";

    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphScimLayoutTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Gets the selected native targets.</summary>
    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_ManyNewMembers_VerifiesEdgesInPages(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        var few = await AddMembersAsync(database, 10, cancellationToken);

        // Act
        var many = await AddMembersAsync(database, 120, cancellationToken);

        // Assert
        _output.WriteLine($"{target}: 10 members {few} commands, 120 members {many} commands");
        Assert.Equal(few, many);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task SaveChangesAsync_ManyRemovedMembers_VerifiesEdgesInPages(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        var few = await RemoveMembersAsync(database, 10, cancellationToken);

        // Act
        var many = await RemoveMembersAsync(database, 120, cancellationToken);

        // Assert
        Assert.Equal(few, many);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task SaveChangesAsync_RemovedMembers_SkipsTheSecondReadOfTheRemovedEdges(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await BeginAsync(host, 4, cancellationToken);
        host.AddRange(Edge((0, 1)), Edge((0, 2)), Edge((0, 3)));
        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        host.RemoveRange(Edge((0, 1)), Edge((0, 2)));
        using var observation = database.Probe.Observe();

        // Act
        var (added, removed) = await SaveAsync(host, cancellationToken);

        // Assert
        Assert.Empty(added);
        Assert.Equal([(0, 1), (0, 2)], removed.Order());
        Assert.DoesNotContain(database.Probe.Commands, command => IsRemovalCheck(command.Sql));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_RemovedMembers_ReadsTheRemovedEdgesAgainAfterTheSave(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await BeginAsync(host, 4, cancellationToken);
        host.AddRange(Edge((0, 1)), Edge((0, 2)), Edge((0, 3)));
        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        host.RemoveRange(Edge((0, 1)), Edge((0, 2)));
        var writer = host
            .Graph<Membership>()
            .InGraph(InventoryKey)
            .Structural()
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        await writer
            .WithReachabilityDelta(writer.ReachabilityDelta())
            .WithDirectChanges()
            .ExecuteAsync(
                (_, saveToken) => host.SaveGraphHostChangesAsync(host.SaveChangesAsync, saveToken),
                (_, _) => Task.CompletedTask,
                cancellationToken);

        // Assert
        Assert.Contains(database.Probe.Commands, command => IsRemovalCheck(command.Sql));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task SaveChangesAsync_SaveCommandsInterceptor_ChecksTheSaveOnceAndEveryEdgeInItsBatch(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var recorder = new SaveRecorder();
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext(interceptor: recorder);
        await using var transaction = await BeginAsync(host, 121, cancellationToken);
        host.AddRange(
            Enumerable
                .Range(1, 120)
                .Select(index => Edge((0, index))));

        recorder.Clear();

        // Act
        var (added, _) = await SaveAsync(host, cancellationToken);

        // Assert
        Assert.Equal(120, added.Count);
        Assert.Equal(1, recorder.Saves);
        Assert.Equal(
            120,
            recorder.Entries.Count(entry => entry.ToEntityEntry()
                .Entity is Member));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task SaveChangesAsync_SaveCommandsInterceptorRejectsTheEdges_RestoresTheGraph(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var recorder = new SaveRecorder { RejectEdges = true };
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext(interceptor: recorder);
        await using var transaction = await BeginAsync(host, 3, cancellationToken);
        host.AddRange(Edge((0, 1)), Edge((1, 2)));

        // Act
        var failure = await Record.ExceptionAsync(() => SaveAsync(host, cancellationToken));
        host.ChangeTracker.Clear();
        var edges = await host
            .Set<Member>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Same(recorder.Rejection, failure);
        Assert.Equal(0, edges);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task SaveChangesAsync_SuccessiveMixedSaves_ReportsTheExactClosureDifference(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await BeginAsync(host, 12, cancellationToken);

        // WHY: The fixed seed covers cycles, self edges, alternative paths and saves that add and remove together.
        var random = new Random(20261216);
        HashSet<(int Source, int Target)> edges = [];
        List<string> expected = [];
        List<string> actual = [];
        using var observation = database.Probe.Observe();

        // Act
        for (var round = 0; round < 40; round++)
        {
            var before = Closure(edges);
            var touched = Enumerable
                .Range(0, random.Next(1, 5))
                .Select(_ => (random.Next(12), random.Next(12)))
                .ToHashSet();

            foreach (var pair in touched)
            {
                if (edges.Remove(pair))
                {
                    host.Remove(Edge(pair));
                }
                else
                {
                    edges.Add(pair);
                    host.Add(Edge(pair));
                }
            }

            var after = Closure(edges);
            expected.Add(Describe(round, after.Except(before), before.Except(after)));
            var (added, removed) = await SaveAsync(host, cancellationToken);
            actual.Add(Describe(round, added, removed));
            host.ChangeTracker.Clear();
        }

        // Assert
        Assert.Equal(expected, actual);
        Assert.DoesNotContain(database.Probe.Commands, command => IsInstanceCapture(command.Sql));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task SaveChangesAsync_DeletedNodeWithItsEdges_ReportsItsLostPaths(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await BeginAsync(host, 4, cancellationToken);
        host.AddRange(Edge((0, 1)), Edge((1, 2)), Edge((2, 3)));
        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        host.RemoveRange(Edge((0, 1)), Edge((1, 2)), new Resource { StorageKey = Key(1) });

        // Act
        var (added, removed) = await SaveAsync(host, cancellationToken);

        // Assert
        Assert.Empty(added);
        Assert.Equal([(0, 1), (0, 2), (0, 3), (1, 2), (1, 3)], removed.Order());
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task SaveChangesAsync_AnotherInstanceChanges_ReportsOnlyTheRequestedInstance(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var other = new string('2', 64);
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await BeginAsync(host, 2, cancellationToken);
        host.Add(new Inventory { Id = other });
        host.AddRange(
            Enumerable
                .Range(10, 3)
                .Select(index => new Reservation { StorageKey = Key(index) }));

        await host.SaveChangesAsync(cancellationToken);
        host.AddRange(
            Enumerable
                .Range(10, 3)
                .Select(index => new Resource
                {
                    InventoryDigest = other,
                    StorageKey = Key(index),
                }));

        await host.SaveChangesAsync(cancellationToken);
        var removedElsewhere = new Member
        {
            InventoryDigest = other,
            GroupKey = Key(10),
            MemberKey = Key(11),
        };

        host.Add(removedElsewhere);
        await host.SaveChangesAsync(cancellationToken);
        host.Remove(removedElsewhere);
        host.Add(
            new Member
            {
                InventoryDigest = other,
                GroupKey = Key(11),
                MemberKey = Key(12),
            });

        host.Add(Edge((0, 1)));
        var writer = host
            .Graph<Membership>()
            .InGraph(InventoryKey)
            .Structural()
            .Mutations();

        GraphMutationSnapshot<string, string, SimpleEdgeKey<string>>? snapshot = null;

        // Act
        await writer
            .WithReachabilityDelta(writer.ReachabilityDelta())
            .WithDirectChanges()
            .SaveChangesAsync(
                host.SaveChangesAsync,
                async (effects, readToken) => snapshot = await effects.ReadAllAsync(readToken),
                cancellationToken);

        // Assert
        Assert.NotNull(snapshot);
        Assert.Equal(
            (Key(0), Key(1)),
            Assert.Single(snapshot.Added!.Select(pair => (pair.Source.Key, pair.Target.Key))));

        Assert.Empty(snapshot.Removed!);
        Assert.Equal(
            (Key(0), Key(1)),
            Assert.Single(snapshot.DirectEdges!.Select(change => (change.Edge.Source, change.Edge.Target))));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task SaveChangesAsync_TriggerWritesAnotherEdge_ReportsItThroughTheCompleteComparison(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await CreateTriggerAsync(host, cancellationToken);
        await using var transaction = await BeginAsync(host, 3, cancellationToken);
        host.Add(Edge((0, 1)));
        host.Add(new Reservation { StorageKey = new string('f', 64) });
        using var observation = database.Probe.Observe();

        // Act
        var (added, removed) = await SaveAsync(host, cancellationToken);

        // Assert
        Assert.Equal([(0, 1), (0, 2)], added.Order());
        Assert.Empty(removed);
        Assert.Contains(database.Probe.Commands, command => IsInstanceCapture(command.Sql));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task SaveChangesAsync_AccountCannotSeeTheTrigger_ReportsItsEdgeThroughTheCompleteComparison(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var administrator = database.CreateContext();
        await CreateTriggerAsync(administrator, cancellationToken);
        var name = GraphFixtureIdentifier.AccountName("scim");
        var password = Guid
            .NewGuid()
            .ToString("N");

        await ExecuteAsync(administrator, $"CREATE USER '{name}'@'%' IDENTIFIED BY '{password}'", cancellationToken);

        try
        {
            await ExecuteAsync(
                administrator,
                $"""
                GRANT SELECT, INSERT, UPDATE, DELETE, CREATE TEMPORARY TABLES
                ON `{administrator.Database.GetDbConnection().Database}`.* TO '{name}'@'%'
                """,
                cancellationToken);

            await using var host = database.CreateContext();
            host.Database.SetConnectionString(
                new MySqlConnectionStringBuilder(administrator.Database.GetConnectionString()!)
                {
                    UserID = name,
                    Password = password,
                    Pooling = false,
                }.ConnectionString);

            await using var transaction = await BeginAsync(host, 3, cancellationToken);
            host.Add(Edge((0, 1)));
            host.Add(new Reservation { StorageKey = new string('f', 64) });

            // Act
            var (added, removed) = await SaveAsync(host, cancellationToken);

            // Assert
            Assert.Equal([(0, 1), (0, 2)], added.Order());
            Assert.Empty(removed);
        }
        finally
        {
            await ExecuteAsync(administrator, $"DROP USER '{name}'@'%'", CancellationToken.None);
        }
    }

    private static async Task ExecuteAsync(
        NativeContext host,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await host.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await using var command = host
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = sql;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            await host.Database.CloseConnectionAsync();
        }
    }

    private static Task CreateTriggerAsync(
        NativeContext host,
        CancellationToken cancellationToken
    ) => ExecuteAsync(
        host,
        """
        CREATE TRIGGER `AddEdge` AFTER INSERT ON `Reservation` FOR EACH ROW
        INSERT INTO `Member` (`InventoryDigest`, `GroupKey`, `MemberKey`, `Position`, `DisplayBucket`)
        SELECT `InventoryDigest`, MIN(`StorageKey`), MAX(`StorageKey`), 0, 0 FROM `Resource`
        GROUP BY `InventoryDigest` HAVING NEW.`StorageKey` LIKE 'f%'
        """,
        cancellationToken);

    private static async Task<int> RemoveMembersAsync(
        NativeDatabase database,
        int count,
        CancellationToken cancellationToken
    )
    {
        await using var host = database.CreateContext();
        await using var transaction = await BeginAsync(host, count + 1, cancellationToken);
        var members = Enumerable
            .Range(1, count)
            .Select(index => (object)Edge((0, index)))
            .ToArray();

        host.AddRange(members);
        await host.SaveChangesAsync(cancellationToken);
        host.RemoveRange(members);
        using var observation = database.Probe.Observe();
        var before = database.Probe.Commands.Count;
        var (added, removed) = await SaveAsync(host, cancellationToken);
        Assert.Empty(added);
        Assert.Equal(count, removed.Count);

        return database.Probe.Commands.Count - before;
    }

    /// <summary>Recognizes the read after the save that requires every removed edge to be absent.</summary>
    private static bool IsRemovalCheck(
        string sql
    ) => sql.StartsWith("SELECT q.i FROM", StringComparison.Ordinal);

    private static bool IsInstanceCapture(
        string sql
    ) => sql.Contains("`Broken`", StringComparison.Ordinal);

    private static Member Edge(
        (int Source, int Target) pair
    ) => new()
    {
        GroupKey = Key(pair.Source),
        MemberKey = Key(pair.Target),
    };

    private static string Describe(
        int round,
        IEnumerable<(int, int)> added,
        IEnumerable<(int, int)> removed
    ) => $"{round}: +{string.Join(' ', added.Order())} -{string.Join(' ', removed.Order())}";

    /// <summary>Computes every positive path independently of the database.</summary>
    private static HashSet<(int Source, int Target)> Closure(
        HashSet<(int Source, int Target)> edges
    )
    {
        var pairs = edges.ToHashSet();

        while (true)
        {
            var next = pairs
                .SelectMany(pair => edges
                    .Where(edge => edge.Source == pair.Target)
                    .Select(edge => (pair.Source, edge.Target)))
                .Where(pair => !pairs.Contains(pair))
                .ToArray();

            if (next.Length == 0)
            {
                return pairs;
            }

            pairs.UnionWith(next);
        }
    }

    private static async Task<(IReadOnlyList<(int, int)> Added, IReadOnlyList<(int, int)> Removed)> SaveAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        var writer = host
            .Graph<Membership>()
            .InGraph(InventoryKey)
            .Structural()
            .Mutations();

        List<(int, int)> added = [];
        List<(int, int)> removed = [];
        await writer
            .WithReachabilityDelta(
                writer
                    .ReachabilityDelta()
                    .Structural()
                    .IncludingCyclicSelfPairs())
            .SaveChangesAsync(
                host.SaveChangesAsync,
                async (effects, readToken) =>
                {
                    added = Pairs(await effects.Reachability!.Added.ToListAsync(readToken));
                    removed = Pairs(await effects.Reachability.Removed.ToListAsync(readToken));
                },
                cancellationToken);

        return (added, removed);

        static List<(int, int)> Pairs(
            IEnumerable<GraphReachabilityChange<string, string>> changes
        ) => changes
            .Select(change => (Index(change.Source.Key), Index(change.Target.Key)))
            .ToList();

        static int Index(
            string key
        ) => int.Parse(key.AsSpan(48), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    private static async Task<IDbContextTransaction> BeginAsync(
        NativeContext host,
        int count,
        CancellationToken cancellationToken
    )
    {
        var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        host.Add(new Inventory { Id = InventoryKey });
        host.AddRange(
            Enumerable
                .Range(0, count)
                .Select(index => new Reservation { StorageKey = Key(index) }));

        await host.SaveChangesAsync(cancellationToken);
        host.AddRange(
            Enumerable
                .Range(0, count)
                .Select(index => new Resource { StorageKey = Key(index) }));

        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();

        return transaction;
    }

    private static async Task<int> AddMembersAsync(
        NativeDatabase database,
        int count,
        CancellationToken cancellationToken
    )
    {
        await using var host = database.CreateContext();
        await using var transaction = await BeginAsync(host, count + 1, cancellationToken);
        host.AddRange(
            Enumerable
                .Range(1, count)
                .Select(index => new Member
                {
                    GroupKey = Key(0),
                    MemberKey = Key(index),
                    Position = index,
                    DisplayBucket = index,
                    Display = "Member",
                }));

        var writer = host
            .Graph<Membership>()
            .InGraph(InventoryKey)
            .Structural()
            .Mutations();

        var added = 0;
        var edges = 0;
        using var observation = database.Probe.Observe();
        var before = database.Probe.Commands.Count;

        await writer
            .WithReachabilityDelta(
                writer
                    .ReachabilityDelta()
                    .Structural()
                    .IncludingCyclicSelfPairs())
            .WithDirectChanges()
            .SaveChangesAsync(
                host.SaveChangesAsync,
                async (effects, readToken) =>
                {
                    var snapshot = await effects.ReadAllAsync(readToken);
                    added = snapshot.Added!.Count;
                    edges = snapshot.DirectEdges!.Count;
                },
                cancellationToken);

        Assert.Equal(count, added);
        Assert.Equal(count, edges);

        return database.Probe.Commands.Count - before;
    }

    private static string Key(
        int index
    ) => index.ToString("x64", CultureInfo.InvariantCulture);

    private Task<NativeDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken
    ) => _fixture.CreateDatabaseAsync(
        target,
        Configure,
        hostFilters: false,
        accessRuleFilter: false,
        cancellationToken: cancellationToken);

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<Inventory>()
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Reservation>()
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageKey);

        var resource = model
            .Entity<Resource>()
            .UseStorageEngine("InnoDB");

        resource.HasKey(row => row.StorageKey);
        resource.HasAlternateKey(row => new
        {
            row.InventoryDigest,
            row.StorageKey,
        });

        resource
            .HasOne<Reservation>()
            .WithMany()
            .HasForeignKey(row => row.StorageKey)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<Member>()
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.InventoryDigest,
                row.GroupKey,
                row.MemberKey,
            });

        foreach (var property in model
            .Model
            .GetEntityTypes()
            .SelectMany(entity => entity.GetProperties())
            .Where(property => property.ClrType == typeof(string) && property.Name != nameof(Member.Display)))
        {
            property.SetColumnType("char(64)");
            property.SetMaxLength(64);
            property.SetCollation("utf8mb4_bin");
        }

        model.HasGraph<Membership>(graph =>
        {
            graph
                .HasIdentity("test.scim.layout")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<Inventory>(role => role.HasGraphKey(row => row.Id));
            graph.HostNodes<Resource>(role => role
                .HasGraphKey(row => row.InventoryDigest)
                .HasNodeKey(row => row.StorageKey)
                .HasEntity(row => row));

            graph.Edges<Member>(role => role
                .HasGraphKey(row => row.InventoryDigest)
                .HasSource(row => row.GroupKey)
                .HasTarget(row => row.MemberKey));
        });
    }

    private sealed class SaveRecorder : IGraphSaveCommandsInterceptor
    {
        internal int Saves { get; private set; }
        internal List<IUpdateEntry> Entries { get; } = [];
        internal bool RejectEdges { get; init; }
        internal InvalidOperationException Rejection { get; } = new("rejected");

        public void SavingCommands(
            DbContext context
        ) => Saves++;

        public void ExecutingBatch(
            DbContext context,
            IReadOnlyList<IUpdateEntry> entries
        )
        {
            if (RejectEdges
                && entries.Any(entry => entry.ToEntityEntry()
                    .Entity is Member))
            {
                throw Rejection;
            }

            Entries.AddRange(entries);
        }

        internal void Clear()
        {
            Saves = 0;
            Entries.Clear();
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Membership : GraphAccess<string, string>;

    private sealed class Inventory
    {
        public required string Id { get; init; }
    }

    private sealed class Reservation
    {
        public required string StorageKey { get; init; }
    }

    private sealed class Resource
    {
        public string InventoryDigest { get; init; } = InventoryKey;
        public required string StorageKey { get; init; }
    }

    private sealed class Member
    {
        public string InventoryDigest { get; init; } = InventoryKey;
        public required string GroupKey { get; init; }
        public required string MemberKey { get; init; }
        public int Position { get; init; }
        public long DisplayBucket { get; init; }
        public string? Display { get; init; }
    }
}
