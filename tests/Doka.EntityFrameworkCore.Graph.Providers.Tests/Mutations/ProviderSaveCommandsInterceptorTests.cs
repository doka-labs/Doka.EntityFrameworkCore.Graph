namespace Doka.Graph.Providers.Tests;

/// <summary>Verifies the application's checks at the points where a save becomes database commands.</summary>
public sealed class ProviderSaveCommandsInterceptorTests
{
    private const string Instance = "main";
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderSaveCommandsInterceptorTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>A large save must reach the application once, and every entry exactly once in its batch.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveChangesAsync_ManyRows_ChecksTheSaveOnceAndEveryEntryInItsBatch(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var recorder = new Recorder();
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = await OpenAsync(database, recorder, null, cancellationToken);
        host.AddRange(
            Enumerable
                .Range(1, 40)
                .Select(id => new Note { Id = id }));

        // Act
        await host.SaveChangesAsync(cancellationToken);

        // Assert
        Assert.Equal(1, recorder.Saves);
        Assert.Equal(
            Enumerable.Range(1, 40),
            recorder
                .Entries
                .Select(entry => ((Note)entry.ToEntityEntry()
                    .Entity).Id)
                .Order());
    }

    /// <summary>An interceptor registered as a service must also check a coordinated save of graph edges.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveGraphHostChangesAsync_GraphEdges_ChecksThemWithAnInterceptorService(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var recorder = new Recorder();
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = await OpenAsync(database, null, recorder, cancellationToken);
        host.AddRange(Edge(0, 1), Edge(1, 2), Edge(2, 3));

        // Act
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);

        // Assert
        Assert.Equal(1, recorder.Saves);
        Assert.Equal(
            3,
            recorder.Entries.Count(entry => entry.ToEntityEntry()
                .Entity is Link));
    }

    /// <summary>A rejected ordinary save must write nothing and leave the transaction usable.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveChangesAsync_InterceptorRejectsABatch_WritesNothingAndKeepsTheTransaction(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var recorder = new Recorder
        {
            Reject = entry => entry.ToEntityEntry()
                .Entity is Note { Id: 3 },
        };

        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = await OpenAsync(database, recorder, null, cancellationToken);
        await using var transaction = await BeginAsync(host, cancellationToken);
        host.AddRange(
            Enumerable
                .Range(1, 5)
                .Select(id => new Note { Id = id }));

        // Act
        var failure = await Record.ExceptionAsync(() => host.SaveChangesAsync(cancellationToken));
        host.ChangeTracker.Clear();
        recorder.Reject = null;
        host.Add(new Note { Id = 9 });
        await host.SaveChangesAsync(cancellationToken);
        var stored = await host
            .Set<Note>()
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Same(recorder.Rejection, failure);
        Assert.Equal([9], stored);
    }

    /// <summary>A rejected graph save must leave the graph as it was before the group.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveChangesAsync_InterceptorRejectsAGraphSave_RestoresTheGraph(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var recorder = new Recorder
        {
            Reject = entry => entry.ToEntityEntry()
                .Entity is Link,
        };

        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = await OpenAsync(database, recorder, null, cancellationToken);
        await using var transaction = await BeginAsync(host, cancellationToken);
        host.Add(Edge(0, 1));
        var writer = host
            .Graph<SavedGraph>()
            .InGraph(Instance)
            .Structural()
            .Mutations();

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .WithReachabilityDelta(writer.ReachabilityDelta())
            .SaveChangesAsync(host.SaveChangesAsync, (_, _) => Task.CompletedTask, cancellationToken));

        host.ChangeTracker.Clear();
        var edges = await host
            .Set<Link>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Same(recorder.Rejection, failure);
        Assert.Equal(0, edges);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>A context whose model has no graph must still reach the application's check.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveChangesAsync_ModelWithoutGraph_ChecksTheSave(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var recorder = new Recorder();
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<PlainContext>(options => new PlainContext(options, recorder));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        host.AddRange(new Note { Id = 1 }, new Note { Id = 2 });

        // Act
        await host.SaveChangesAsync(cancellationToken);

        // Assert
        Assert.Equal(1, recorder.Saves);
        Assert.Equal(2, recorder.Entries.Count);
    }

    /// <summary>A replaced batch preparer must not skip the check on a graph that needs no Host proofs.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveChangesAsync_ForeignBatchPreparerOnAGraphModel_RejectsTheSave(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var recorder = new Recorder();
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<SavedContext>(options
            => new SavedContext(options, recorder, null, foreignPreparer: true));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        host.Add(new Note { Id = 1 });

        // Act
        var error = await Record.ExceptionAsync(() => host.SaveChangesAsync(cancellationToken));

        // Assert
        Assert.Contains(
            "exact scoped wrappers",
            Assert.IsType<InvalidOperationException>(error)
                .Message);

        Assert.Equal(0, recorder.Saves);
    }

    /// <summary>A replaced batch preparer must not skip the check of a model without a graph.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveChangesAsync_ForeignBatchPreparerOnAModelWithoutGraph_RejectsTheSave(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var recorder = new Recorder();
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<PlainContext>(options => new PlainContext(options, recorder, foreignPreparer: true));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        host.Add(new Note { Id = 1 });

        // Act
        var error = await Record.ExceptionAsync(() => host.SaveChangesAsync(cancellationToken));

        // Assert
        Assert.Contains(
            "exact scoped wrappers",
            Assert.IsType<InvalidOperationException>(error)
                .Message);

        Assert.Equal(0, recorder.Saves);
    }

    /// <summary>Without an application check, a model without a graph keeps the services the application chose.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveChangesAsync_ForeignBatchPreparerWithoutACheck_KeepsTheApplicationServices(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<PlainContext>(options => new PlainContext(options, null, foreignPreparer: true));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        host.Add(new Note { Id = 1 });

        // Act
        var written = await host.SaveChangesAsync(cancellationToken);

        // Assert
        Assert.Equal(0, written);
    }

    private static async Task<SavedContext> OpenAsync(
        ProviderDatabase database,
        Recorder? configured,
        Recorder? injected,
        CancellationToken cancellationToken
    )
    {
        var host = database.CreateContext<SavedContext>(options => new SavedContext(options, configured, injected));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        host.Add(new Scope { Id = Instance });
        host.AddRange(
            Enumerable
                .Range(0, 4)
                .Select(index => new Item
                {
                    InstanceId = Instance,
                    Key = KeyOf(index),
                }));

        await using (var transaction = await BeginAsync(host, cancellationToken))
        {
            await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        host.ChangeTracker.Clear();
        configured?.Clear();
        injected?.Clear();

        return host;
    }

    private static Task<IDbContextTransaction> BeginAsync(
        DbContext host,
        CancellationToken cancellationToken
    ) => host.Database.BeginTransactionAsync(ProviderTarget.MutationIsolation, cancellationToken);

    private static string KeyOf(
        int index
    ) => "n" + index.ToString("D2", CultureInfo.InvariantCulture);

    private static Link Edge(
        int source,
        int target
    ) => new()
    {
        InstanceId = Instance,
        Source = KeyOf(source),
        Target = KeyOf(target),
    };

    private sealed class Recorder : IGraphSaveCommandsInterceptor
    {
        internal int Saves { get; private set; }
        internal List<IUpdateEntry> Entries { get; } = [];
        internal Func<IUpdateEntry, bool>? Reject { get; set; }
        internal InvalidOperationException Rejection { get; } = new("rejected");

        public void SavingCommands(
            DbContext context
        ) => Saves++;

        public void ExecutingBatch(
            DbContext context,
            IReadOnlyList<IUpdateEntry> entries
        )
        {
            if (Reject is { } reject
                && entries.Any(reject))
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

    /// <summary>Stands for an application's own batch preparer that sends nothing.</summary>
    [UsedImplicitly]
    private sealed class ForeignPreparer : ICommandBatchPreparer
    {
        public IEnumerable<ModificationCommandBatch> BatchCommands(
            IList<IUpdateEntry> entries,
            IUpdateAdapter updateAdapter
        ) => [];

        public IEnumerable<ModificationCommandBatch> CreateCommandBatches(
            IEnumerable<IReadOnlyModificationCommand> commandSet,
            bool moreCommandSets
        ) => [];

        public void ResetState() { }

        public Task ResetStateAsync(
            CancellationToken cancellationToken = default
        ) => Task.CompletedTask;
    }

    /// <summary>Registers an interceptor as a scoped service, as libraries do through their own options.</summary>

    // WHY: The recorder belongs to the context, so the extension stays free of state and registers the interceptor
    // the way an application service does.
    private sealed class InjectedInterceptor : IDbContextOptionsExtension
    {
        internal InjectedInterceptor()
        {
            Info = new ExtensionInfo(this);
        }

        public DbContextOptionsExtensionInfo Info { get; }

        public void ApplyServices(
            IServiceCollection services
        ) => services.AddScoped<IInterceptor>(provider => ((SavedContext)provider
            .GetRequiredService<ICurrentDbContext>()
            .Context).Injected!);

        public void Validate(
            IDbContextOptions options
        ) { }

        private sealed class ExtensionInfo : DbContextOptionsExtensionInfo
        {
            internal ExtensionInfo(
                IDbContextOptionsExtension extension
            ) : base(extension) { }

            public override bool IsDatabaseProvider => false;
            public override string LogFragment => string.Empty;

            public override int GetServiceProviderHashCode() => 0;

            public override bool ShouldUseSameServiceProvider(
                DbContextOptionsExtensionInfo other
            ) => other is ExtensionInfo;

            public override void PopulateDebugInfo(
                IDictionary<string, string> debugInfo
            ) { }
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

    private sealed class PlainContext : DbContext
    {
        private readonly bool _foreignPreparer;
        private readonly Recorder? _recorder;

        public PlainContext(
            DbContextOptions<PlainContext> options,
            Recorder? recorder,
            bool foreignPreparer = false
        ) : base(options)
        {
            _recorder = recorder;
            _foreignPreparer = foreignPreparer;
        }

        // WHY: This one-off model owns its provider lifetime. Cached, it would count toward EF's limit of twenty
        // internal service providers per process, which other tests turn into an error.
        protected override void OnConfiguring(
            DbContextOptionsBuilder options
        )
        {
            options.EnableServiceProviderCaching(false);

            if (_recorder is not null)
            {
                options.AddInterceptors(_recorder);
            }

            if (_foreignPreparer)
            {
                options.ReplaceService<ICommandBatchPreparer, ForeignPreparer>();
            }
        }

        protected override void OnModelCreating(
            ModelBuilder model
        ) => model
            .Entity<Note>()
            .Property(row => row.Id)
            .ValueGeneratedNever();
    }

    private sealed class SavedContext : DbContext
    {
        private readonly Recorder? _configured;
        private readonly bool _foreignPreparer;

        public SavedContext(
            DbContextOptions<SavedContext> options,
            Recorder? configured,
            Recorder? injected,
            bool foreignPreparer = false
        ) : base(options)
        {
            _configured = configured;
            Injected = injected;
            _foreignPreparer = foreignPreparer;
        }

        internal Recorder? Injected { get; }

        // WHY: This one-off model owns its provider lifetime. Cached, it would count toward EF's limit of twenty
        // internal service providers per process, which other tests turn into an error.
        protected override void OnConfiguring(
            DbContextOptionsBuilder options
        )
        {
            options.EnableServiceProviderCaching(false);

            if (_configured is not null)
            {
                options.AddInterceptors(_configured);
            }

            if (Injected is not null)
            {
                ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(new InjectedInterceptor());
            }

            if (_foreignPreparer)
            {
                options.ReplaceService<ICommandBatchPreparer, ForeignPreparer>();
            }
        }

        protected override void OnModelCreating(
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
                    .HasIdentity("testing.save-commands")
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
    }
}
