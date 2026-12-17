namespace Doka.Graph.Providers.Tests;

/// <summary>Verifies the delta of one Host save, which is derived from its edge changes on every provider.</summary>
public sealed class ProviderSavedChangesDeltaTests
{
    private const string Instance = "main";
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderSavedChangesDeltaTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets the selected targets whose provider places tables in schemas.</summary>
    public static TheoryData<string> SchemaTargets
    {
        get
        {
            var data = new TheoryData<string>();

            foreach (var target in ProviderTarget.Selected())
            {
                if (!target.IsSqlite)
                {
                    data.Add(target.Alias);
                }
            }

            return data;
        }
    }

    /// <summary>Cycles, self edges, alternative paths and mixed saves must match an independent closure.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveChangesAsync_SuccessiveMixedSaves_ReportsTheExactClosureDifference(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = await OpenAsync(database, 12, cancellationToken);
        await using var transaction = await BeginAsync(host, cancellationToken);
        var random = new Random(20261216);
        HashSet<(int Source, int Target)> edges = [];
        List<string> expected = [];
        List<string> actual = [];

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
            var (added, removed) = await SaveAsync(host, Instance, cancellationToken);
            actual.Add(Describe(round, added, removed));
            host.ChangeTracker.Clear();
        }

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>Graph tables in their own schema must keep the exact delta of every save.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SchemaTargets))]
    public async Task SaveChangesAsync_TablesInASchema_ReportsTheExactClosureDifference(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = await OpenAsync(database, 4, cancellationToken, schema: true);
        await using var transaction = await BeginAsync(host, cancellationToken);
        host.AddRange(Edge((0, 1)), Edge((1, 2)));
        await SaveAsync(host, Instance, cancellationToken);
        host.ChangeTracker.Clear();
        host.Add(Edge((2, 3)));
        host.Remove(Edge((0, 1)));

        // Act
        var (added, removed) = await SaveAsync(host, Instance, cancellationToken);

        // Assert
        Assert.Equal(new[] { (1, 3), (2, 3) }, added.Order());
        Assert.Equal(new[] { (0, 1), (0, 2) }, removed.Order());
    }

    /// <summary>A save must not copy the instance, unlike a group of arbitrary work on the same graph.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveChangesAsync_OneNewEdge_DoesNotCopyTheInstance(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = await OpenAsync(database, 4, cancellationToken);
        await using var transaction = await BeginAsync(host, cancellationToken);
        var writer = Writer(host, Instance);
        var capture = writer.WithReachabilityDelta(writer.ReachabilityDelta());
        long saved = -1;
        long compared = -1;

        // Act
        host.Add(Edge((0, 1)));
        await capture.SaveChangesAsync(
            host.SaveChangesAsync,
            async (_, readToken) => saved = await CountCopiesAsync(readToken),
            cancellationToken);

        host.Add(Edge((1, 2)));
        await capture.ExecuteAsync(
            (_, saveToken) => host.SaveGraphHostChangesAsync(host.SaveChangesAsync, saveToken),
            async (_, readToken) => compared = await CountCopiesAsync(readToken),
            cancellationToken);

        // Assert
        Assert.Equal(0, saved);
        Assert.True(compared > 0);

        Task<long> CountCopiesAsync(
            CancellationToken readToken
        ) => ProviderDatabaseBeforeImageTests.CountPrivateTablesAsync(host, database.Target, readToken);
    }

    /// <summary>A deleted node no longer provides its key; the removed edges must name it.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveChangesAsync_DeletedNodeWithItsEdges_ReportsItsLostPaths(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = await OpenAsync(database, 4, cancellationToken);
        await using var transaction = await BeginAsync(host, cancellationToken);
        host.AddRange(Edge((0, 1)), Edge((1, 2)), Edge((2, 3)));
        await SaveAsync(host, Instance, cancellationToken);
        host.ChangeTracker.Clear();
        host.RemoveRange(Edge((0, 1)), Edge((1, 2)), Node(Instance, 1));

        // Act
        var (added, removed) = await SaveAsync(host, Instance, cancellationToken);

        // Assert
        Assert.Empty(added);
        Assert.Equal([(0, 1), (0, 2), (0, 3), (1, 2), (1, 3)], removed.Order());
    }

    /// <summary>A save can change two graph instances; the delta belongs to the requested one.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveChangesAsync_AnotherInstanceChanges_ReportsOnlyTheRequestedInstance(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = await OpenAsync(database, 4, cancellationToken);
        await using var transaction = await BeginAsync(host, cancellationToken);
        host.Add(Edge((2, 3), "other"));
        await SaveAsync(host, "other", cancellationToken);
        host.ChangeTracker.Clear();
        host.Add(Edge((0, 1)));
        host.Add(Edge((1, 2), "other"));
        host.Remove(Edge((2, 3), "other"));

        // Act
        var (added, removed) = await SaveAsync(host, Instance, cancellationToken);

        // Assert
        Assert.Equal([(0, 1)], added);
        Assert.Empty(removed);
    }

    /// <summary>A trigger writes an edge that EF Core does not know; the complete comparison must find it.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveChangesAsync_TriggerWritesAnotherEdge_ReportsItThroughTheCompleteComparison(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = await OpenAsync(database, 4, cancellationToken);

        foreach (var statement in TriggerSql(host.Database.ProviderName!))
        {
            await host.Database.ExecuteSqlRawAsync(statement, cancellationToken);
        }

        await using var transaction = await BeginAsync(host, cancellationToken);
        host.Add(Edge((0, 1)));
        host.Add(new Note { Id = 1 });

        // Act
        var (added, removed) = await SaveAsync(host, Instance, cancellationToken);

        // Assert
        Assert.Equal([(0, 1), (2, 3)], added.Order());
        Assert.Empty(removed);
    }

    /// <summary>A conflict clause removes an edge without EF Core; the delta must report its loss.</summary>
    [Theory]
    [InlineData("ON CONFLICT REPLACE")]
    [InlineData("ON  CONFLICT REPLACE")]
    [InlineData("ON\nCONFLICT REPLACE")]
    [InlineData("on/* */conflict replace")]
    public async Task SaveChangesAsync_ConflictClauseReplacesAnEdge_ReportsTheLostEdge(
        string clause
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync("sqlite", cancellationToken, initializeSchema: false);
        await using var host = await OpenAsync(database, 4, cancellationToken);
        await using (var command = host
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            await host.Database.OpenConnectionAsync(cancellationToken);
            command.CommandText = "SELECT sql FROM sqlite_schema WHERE type = 'table' AND name = 'Link'";
            var definition = (string)(await command.ExecuteScalarAsync(cancellationToken))!;
            var end = definition.LastIndexOf(')');
            command.CommandText = $"""
                DROP TABLE "Link";
                {definition[..end]}, UNIQUE ("InstanceId", "Target") {clause});
                """;

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var transaction = await BeginAsync(host, cancellationToken);
        host.Add(Edge((0, 2)));
        await SaveAsync(host, Instance, cancellationToken);
        host.ChangeTracker.Clear();
        host.Add(Edge((1, 2)));

        // Act
        var (added, removed) = await SaveAsync(host, Instance, cancellationToken);

        // Assert
        Assert.Equal([(1, 2)], added);
        Assert.Equal([(0, 2)], removed);
    }

    /// <summary>A failed consumer must leave the transaction at its state before the group.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveChangesAsync_ConsumerFails_RestoresTheRowsAndKeepsTheTransactionUsable(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = await OpenAsync(database, 4, cancellationToken);
        await using var transaction = await BeginAsync(host, cancellationToken);
        host.Add(Edge((0, 1)));
        await SaveAsync(host, Instance, cancellationToken);
        host.ChangeTracker.Clear();
        host.Remove(Edge((0, 1)));
        host.Add(Edge((1, 2)));
        var writer = Writer(host, Instance);
        var primary = new InvalidOperationException("consumer");

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .WithReachabilityDelta(writer.ReachabilityDelta())
            .SaveChangesAsync(host.SaveChangesAsync, (_, _) => throw primary, cancellationToken));

        host.ChangeTracker.Clear();
        var retained = await host
            .Set<Link>()
            .Select(row => new
            {
                row.Source,
                row.Target,
            })
            .ToListAsync(cancellationToken);

        var info = failure is null
            ? null
            : GraphFailures.Inspect(failure);

        // Assert
        Assert.Same(primary, failure);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, info?.Disposition);
        Assert.Equal(
            [
                new
                {
                    Source = KeyOf(0),
                    Target = KeyOf(1),
                },
            ],
            retained);
    }

    private static IEnumerable<string> TriggerSql(
        string provider
    )
    {
        var insert = $"""
            INSERT INTO "Link" ("InstanceId", "Source", "Target") VALUES ('{Instance}', '{KeyOf(2)}', '{KeyOf(3)}')
            """;

        return true switch
        {
            _ when provider.EndsWith("Sqlite", StringComparison.Ordinal) =>
                [$"""CREATE TRIGGER "AddLink" AFTER INSERT ON "Note" BEGIN {insert}; END"""],
            _ when provider.EndsWith("PostgreSQL", StringComparison.Ordinal) =>
            [
                $"""
                CREATE FUNCTION add_link() RETURNS trigger LANGUAGE plpgsql AS
                $body$ BEGIN {insert}; RETURN NULL; END $body$
                """,
                """CREATE TRIGGER "AddLink" AFTER INSERT ON "Note" FOR EACH ROW EXECUTE FUNCTION add_link()""",
            ],
            _ => [$"""CREATE TRIGGER "AddLink" ON "Note" AFTER INSERT AS BEGIN SET NOCOUNT ON; {insert}; END"""],
        };
    }

    private static async Task<DbContext> OpenAsync(
        ProviderDatabase database,
        int nodes,
        CancellationToken cancellationToken,
        bool schema = false
    )
    {
        DbContext host = schema
            ? database.CreateContext<SchemaContext>(options => new SchemaContext(options))
            : database.CreateContext<SavedContext>(options => new SavedContext(options));

        await host.Database.EnsureCreatedAsync(cancellationToken);

        foreach (var instance in new[] { Instance, "other" })
        {
            host.Add(new Scope { Id = instance });
            host.AddRange(
                Enumerable
                    .Range(0, nodes)
                    .Select(index => Node(instance, index)));
        }

        await using var transaction = await BeginAsync(host, cancellationToken);
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        host.ChangeTracker.Clear();

        return host;
    }

    private static Task<IDbContextTransaction> BeginAsync(
        DbContext host,
        CancellationToken cancellationToken
    ) => host.Database.BeginTransactionAsync(ProviderTarget.MutationIsolation, cancellationToken);

    private static GraphMutationWriter<string, string, SimpleEdgeKey<string>> Writer(
        DbContext host,
        string instance
    ) => host
        .Graph<SavedGraph>()
        .InGraph(instance)
        .Structural()
        .Mutations();

    private static async Task<(IReadOnlyList<(int, int)> Added, IReadOnlyList<(int, int)> Removed)> SaveAsync(
        DbContext host,
        string instance,
        CancellationToken cancellationToken
    )
    {
        var writer = Writer(host, instance);
        List<(int, int)> added = [];
        List<(int, int)> removed = [];
        await writer
            .WithReachabilityDelta(
                writer
                    .ReachabilityDelta()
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
        ) => int.Parse(key.AsSpan(1), CultureInfo.InvariantCulture);
    }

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

    private static string Describe(
        int round,
        IEnumerable<(int, int)> added,
        IEnumerable<(int, int)> removed
    ) => $"{round}: +{string.Join(' ', added.Order())} -{string.Join(' ', removed.Order())}";

    private static string KeyOf(
        int index
    ) => "n" + index.ToString("D2", CultureInfo.InvariantCulture);

    private static Item Node(
        string instance,
        int index
    ) => new()
    {
        InstanceId = instance,
        Key = KeyOf(index),
    };

    private static Link Edge(
        (int Source, int Target) pair,
        string instance = Instance
    ) => new()
    {
        InstanceId = instance,
        Source = KeyOf(pair.Source),
        Target = KeyOf(pair.Target),
    };

    private static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<Note>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<Scope>()
            .Property(row => row.Id)
            .HasMaxLength(16);

        var item = model.Entity<Item>();
        item.HasKey(row => new
        {
            row.InstanceId,
            row.Key,
        });

        item
            .Property(row => row.InstanceId)
            .HasMaxLength(16);

        item
            .Property(row => row.Key)
            .HasMaxLength(16);

        var link = model.Entity<Link>();
        link.HasKey(row => new
        {
            row.InstanceId,
            row.Source,
            row.Target,
        });

        link
            .Property(row => row.InstanceId)
            .HasMaxLength(16);

        link
            .Property(row => row.Source)
            .HasMaxLength(16);

        link
            .Property(row => row.Target)
            .HasMaxLength(16);

        model.HasGraph<SavedGraph>(graph =>
        {
            graph
                .HasIdentity("testing.saved-delta")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<Scope>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<Item>(source => source
                .HasGraphKey(row => row.InstanceId)
                .HasNodeKey(row => row.Key));

            graph.Edges<Link>(source => source
                .HasGraphKey(row => row.InstanceId)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target));
        });

        foreach (var key in model
            .Model
            .GetEntityTypes()
            .SelectMany(entity => entity.GetForeignKeys()))
        {
            key.DeleteBehavior = DeleteBehavior.Restrict;
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SavedGraph : GraphAccess<string, string>;

    private sealed class Scope
    {
        public required string Id { get; init; }
    }

    private sealed class Item
    {
        public required string InstanceId { get; init; }
        public required string Key { get; init; }
    }

    private sealed class Link
    {
        public required string InstanceId { get; init; }
        public required string Source { get; init; }
        public required string Target { get; init; }
    }

    private sealed class Note
    {
        public int Id { get; init; }
    }

    private sealed class SavedContext : DbContext
    {
        public SavedContext(
            DbContextOptions<SavedContext> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        ) => Configure(model);
    }

    // WHY: A context type of its own keeps the schema model apart in the model cache of EF Core.
    private sealed class SchemaContext : DbContext
    {
        public SchemaContext(
            DbContextOptions<SchemaContext> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model.HasDefaultSchema("graphs");
            Configure(model);
        }
    }
}
