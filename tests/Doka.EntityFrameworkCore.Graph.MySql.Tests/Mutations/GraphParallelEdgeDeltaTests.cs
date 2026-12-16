namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks the set-based delta capture of a graph whose edges may share both endpoints.</summary>
public sealed class GraphParallelEdgeDeltaTests
{
    // WHY: Each unrelated edge adds one origin. The server default of 1000 recursion rounds covers
    // only 498 origins, so this instance is beyond a bound that counts every origin.
    private const int Unrelated = 600;

    private readonly GraphDatabaseFixture _fixture;

    public GraphParallelEdgeDeltaTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets the selected native targets.</summary>
    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_OneOfTwoParallelEdgesRemoved_ReportsNoChange(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await BeginAsync(host, 0, cancellationToken);

        // Act
        var (added, removed) = await DeltaAsync(host, "DELETE FROM `Road` WHERE `Id` = 2", cancellationToken);

        // Assert
        Assert.Empty(added);
        Assert.Empty(removed);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_BothParallelEdgesRemoved_ReportsEachLostPairOnce(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await BeginAsync(host, 0, cancellationToken);

        // Act
        var (added, removed) = await DeltaAsync(host, "DELETE FROM `Road` WHERE `Id` IN (2, 3)", cancellationToken);

        // Assert
        Assert.Empty(added);
        Assert.Equal([(1L, 3L), (1L, 4L), (2L, 3L), (2L, 4L)], removed);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_ParallelEdgeAdded_ReportsNoChange(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await BeginAsync(host, 0, cancellationToken);

        // Act
        var (added, removed) = await DeltaAsync(
            host,
            "INSERT INTO `Road` (`Id`, `MapId`, `Source`, `Target`) VALUES (5, 7, 1, 2)",
            cancellationToken);

        // Assert
        Assert.Empty(added);
        Assert.Empty(removed);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_ManyUnrelatedOrigins_KeepsTheStatementCount(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        var small = await CountAsync(database, 0, cancellationToken);

        // Act
        var large = await CountAsync(database, Unrelated, cancellationToken);

        // Assert
        Assert.Equal(small, large);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_MissingEndpointBesideParallelEdges_RejectsTheDelta(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await BeginAsync(host, 0, cancellationToken);
        await host.Database.ExecuteSqlRawAsync("SET SESSION foreign_key_checks = 0", cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO `Road` (`Id`, `MapId`, `Source`, `Target`) VALUES (6, 7, 2, 99), (7, 7, 2, 99)",
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync("SET SESSION foreign_key_checks = 1", cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => DeltaAsync(
            host,
            "DELETE FROM `Road` WHERE `Id` = 1",
            cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.EndpointIntegrityViolation,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task SaveChangesAsync_MovedAndParallelEdges_ReportsTheExactClosureDifference(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await BeginAsync(host, 0, cancellationToken);
        var random = new Random(20261216);
        Dictionary<long, (long Source, long Target)> edges = new()
        {
            [1] = (1, 2),
            [2] = (2, 3),
            [3] = (2, 3),
            [4] = (3, 4),
        };

        List<string> expected = [];
        List<string> actual = [];
        using var observation = database.Probe.Observe();

        // Act
        for (var round = 0; round < 40; round++)
        {
            var before = Closure(edges.Values);
            Change(host, edges, random);
            var after = Closure(edges.Values);
            expected.Add(Describe(after.Except(before), before.Except(after)));
            var (added, removed) = await SaveAsync(host, cancellationToken);
            actual.Add(Describe(added, removed));
            host.ChangeTracker.Clear();
        }

        // Assert
        Assert.Equal(expected, actual);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("doka_graph_changes", StringComparison.Ordinal));

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains("`Broken`", StringComparison.Ordinal));
    }

    /// <summary>Adds, moves or removes one to four distinct edges of eight.</summary>
    private static void Change(
        NativeContext host,
        Dictionary<long, (long Source, long Target)> edges,
        Random random
    )
    {
        var selected = Enumerable
            .Range(0, random.Next(1, 5))
            .Select(_ => (long)random.Next(1, 9))
            .Distinct();

        foreach (var id in selected)
        {
            var pair = ((long)random.Next(1, 5), (long)random.Next(1, 5));

            if (!edges.TryGetValue(id, out var current))
            {
                host.Add(Road(id, pair));
                edges[id] = pair;

                continue;
            }

            var road = Road(id, current);
            host.Attach(road);

            if (random.Next(2) == 0)
            {
                host.Remove(road);
                edges.Remove(id);
            }
            else
            {
                (road.Source, road.Target) = pair;
                edges[id] = pair;
            }
        }

        static Road Road(
            long id,
            (long Source, long Target) pair
        ) => new()
        {
            Id = id,
            Source = pair.Source,
            Target = pair.Target,
        };
    }

    private static string Describe(
        IEnumerable<(long, long)> added,
        IEnumerable<(long, long)> removed
    ) => $"+{string.Join(' ', added.Order())} -{string.Join(' ', removed.Order())}";

    /// <summary>Computes every positive path independently of the database.</summary>
    private static HashSet<(long Source, long Target)> Closure(
        IEnumerable<(long Source, long Target)> edges
    )
    {
        var pairs = edges.ToHashSet();

        while (true)
        {
            var next = pairs
                .SelectMany(pair => pairs
                    .Where(step => step.Source == pair.Target)
                    .Select(step => (pair.Source, step.Target)))
                .Where(pair => !pairs.Contains(pair))
                .ToArray();

            if (next.Length == 0)
            {
                return pairs;
            }

            pairs.UnionWith(next);
        }
    }

    private static async Task<(IReadOnlyList<(long, long)> Added, IReadOnlyList<(long, long)> Removed)> SaveAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        var writer = host
            .Graph<RoadMap>()
            .InGraph(7L)
            .Structural()
            .Mutations();

        List<(long, long)> added = [];
        List<(long, long)> removed = [];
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
    }

    private static async Task<int> CountAsync(
        NativeDatabase database,
        int unrelated,
        CancellationToken cancellationToken
    )
    {
        await using var host = database.CreateContext();
        await using var transaction = await BeginAsync(host, unrelated, cancellationToken);
        using var observation = database.Probe.Observe();
        var before = database.Probe.Commands.Count;
        var (_, removed) = await DeltaAsync(host, "DELETE FROM `Road` WHERE `Id` IN (2, 3)", cancellationToken);
        Assert.Equal(4, removed.Count);

        return database.Probe.Commands.Count - before;
    }

    private Task<NativeDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken
    ) => _fixture.CreateDatabaseAsync(
        target,
        Configure,
        hostFilters: false,
        accessRuleFilter: false,
        cancellationToken: cancellationToken);

    /// <summary>Seeds 1 -> 2 => 3 -> 4 with two parallel middle edges and separate unrelated edges.</summary>
    private static async Task<IDbContextTransaction> BeginAsync(
        NativeContext host,
        int unrelated,
        CancellationToken cancellationToken
    )
    {
        var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        host.Add(new Map { Id = 7 });
        host.AddRange(
            Enumerable
                .Range(1, 4)
                .Select(id => new Place { Id = id }));

        host.AddRange(
            new Road
            {
                Id = 1,
                Source = 1,
                Target = 2,
            },
            new Road
            {
                Id = 2,
                Source = 2,
                Target = 3,
            },
            new Road
            {
                Id = 3,
                Source = 2,
                Target = 3,
            },
            new Road
            {
                Id = 4,
                Source = 3,
                Target = 4,
            });

        for (var index = 0; index < unrelated; index++)
        {
            var source = 1000 + 2 * index;
            host.AddRange(new Place { Id = source }, new Place { Id = source + 1 });
            host.Add(
                new Road
                {
                    Id = source,
                    Source = source,
                    Target = source + 1,
                });
        }

        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();

        return transaction;
    }

    private static async Task<(IReadOnlyList<(long, long)> Added, IReadOnlyList<(long, long)> Removed)> DeltaAsync(
        NativeContext host,
        string change,
        CancellationToken cancellationToken
    )
    {
        var writer = host
            .Graph<RoadMap>()
            .InGraph(7L)
            .Structural()
            .Mutations();

        List<(long, long)> added = [];
        List<(long, long)> removed = [];

        await writer
            .WithReachabilityDelta(
                writer
                    .ReachabilityDelta()
                    .Structural())
            .ExecuteAsync(
                (_, writeToken) => host.Database.ExecuteSqlRawAsync(change, writeToken),
                async (effects, readToken) =>
                {
                    added = Pairs(await effects.Reachability!.Added.ToListAsync(readToken));
                    removed = Pairs(await effects.Reachability.Removed.ToListAsync(readToken));
                },
                cancellationToken);

        return (added, removed);
    }

    private static List<(long, long)> Pairs(
        IEnumerable<GraphReachabilityChange<long, long>> changes
    ) => changes
        .Select(change => (change.Source.Key, change.Target.Key))
        .Order()
        .ToList();

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<Map>()
            .UseStorageEngine("InnoDB")
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Place>()
            .UseStorageEngine("InnoDB")
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Road>()
            .UseStorageEngine("InnoDB")
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model.HasGraph<RoadMap>(graph =>
        {
            graph
                .HasIdentity("test.parallel.edge.delta")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<Map>(role => role.HasGraphKey(row => row.Id));
            graph.Nodes<Place>(role => role
                .HasGraphKey(row => row.MapId)
                .HasNodeKey(row => row.Id));

            graph.Edges<Road>(role => role
                .HasGraphKey(row => row.MapId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target));
        });
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class RoadMap : GraphAccess<long, long, long>;

    private sealed class Map
    {
        public long Id { get; init; }
    }

    private sealed class Place
    {
        public long Id { get; init; }
        public long MapId { get; init; } = 7;
    }

    private sealed class Road
    {
        public long Id { get; init; }
        public long MapId { get; init; } = 7;
        public long Source { get; set; }
        public long Target { get; set; }
    }
}
