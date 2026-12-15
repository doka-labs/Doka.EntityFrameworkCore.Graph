namespace Doka.Graph.Providers.Tests;

/// <summary>Qualifies source-owned navigation projections and hidden identity ordering on native providers.</summary>
public sealed class ProviderNamedEntityProjectionTests
{
    private static readonly string[] s_expectedProviderNamedEntityProjection1 = ["ProjectionFirst", "ProjectionSecond"];

    private readonly ProviderDatabaseFixture _fixture;

    public ProviderNamedEntityProjectionTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Combines every selected provider with default order and an explicitly constant primary order.</summary>
    public static TheoryData<string, bool> Cases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>
    /// Preserves both named populations, native source/Host filters, two detached entities and key ties.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToListAsync_NamedNavigationProjections_KeepFiltersHiddenOrderAndDetachedEntities(
        string target,
        bool constantOrder
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        var observation = new HostObservation();

        // WHY: This one-off model owns its provider lifetime; ordinary query caching remains enabled.
        await using var host = database.CreateContext<ProjectionContext>(options => new ProjectionContext(
            new DbContextOptionsBuilder<ProjectionContext>(options)
                .AddInterceptors(HostObserver.Instance)
                .EnableServiceProviderCaching(false)
                .Options,
            observation));

        await InitializeAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var query = host
            .Graph<ProjectionGraph>()
            .InGraph(7L)
            .Structural()
            .Nodes
            .SelectEntities<ProjectedHost>();

        observation.Enabled = true;

        // Act
        var entities = await (constantOrder
            ? query.OrderBy(_ => 0)
            : query).ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 92, 11 }, entities.Select(entity => entity.Id));
        Assert.Equal(2, observation.Materializations);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Requires every converted composite coordinate when all candidate join anchors are equal.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_CompositeNavigationProjection_RequiresTheConvertedRemainingKeyCoordinate(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        var observation = new HostObservation();
        await using var host = database.CreateContext<ProjectionContext>(options => new ProjectionContext(
            new DbContextOptionsBuilder<ProjectionContext>(options)
                .AddInterceptors(HostObserver.Instance)
                .EnableServiceProviderCaching(false)
                .Options,
            observation));

        await InitializeAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var query = host
            .Graph<CompositeProjectionGraph>()
            .InGraph(7L)
            .Structural()
            .Nodes
            .SelectEntities<ProjectedHost>()
            .OrderBy(_ => 0);

        observation.Enabled = true;

        // Act
        var entities = await query.ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 92, 11 }, entities.Select(entity => entity.Id));
        Assert.Equal(2, observation.Materializations);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static async Task InitializeAsync(
        ProjectionContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        host.AddRange(new ProjectionInstance { Id = 7 }, new ProjectionInstance { Id = 8 });
        host.AddRange(
            new ProjectedHost
            {
                Id = 92,
                Enabled = true,
            },
            new ProjectedHost
            {
                Id = 11,
                Enabled = true,
            },
            new ProjectedHost
            {
                Id = 33,
                Enabled = true,
            },
            new ProjectedHost
            {
                Id = 44,
                Enabled = true,
            },
            new ProjectedHost
            {
                Id = 55,
                Enabled = false,
            },
            new ProjectedHost
            {
                Id = 66,
                Enabled = true,
            });

        host
            .Set<ProjectionSource>("ProjectionFirst")
            .AddRange(Source(2, 11), Source(3, 33, projects: false), Source(4, 44, visible: false));

        host
            .Set<ProjectionSource>("ProjectionSecond")
            .AddRange(Source(1, 92), Source(5, 55), Source(1, 66, graph: 8));

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
    }

    private static ProjectionSource Source(
        long key,
        long host,
        bool projects = true,
        bool visible = true,
        long graph = 7
    ) => new()
    {
        Id = key,
        TypedId = new ProjectionId(key),
        Family = ProjectionFamily.Member,
        HostId = host,
        Projects = projects,
        Visible = visible,
        GraphId = graph,
    };

    private sealed class ProjectionContext : DbContext
    {
        public ProjectionContext(
            DbContextOptions<ProjectionContext> options,
            HostObservation observation
        ) : base(options)
        {
            Observation = observation;
        }

        internal HostObservation Observation { get; }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            ConfigureHostRows(model);
            ConfigureSources(model);
            ConfigureProjectionGraph(model);
            ConfigureCompositeGraph(model);
        }

        private static void ConfigureHostRows(
            ModelBuilder model
        )
        {
            model
                .Entity<ProjectionInstance>()
                .ToTable("ProjectionInstances")
                .HasKey(row => row.Id);

            model
                .Entity<ProjectionInstance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<ProjectedHost>()
                .ToTable("ProjectedHosts")
                .HasKey(row => row.Id);

            model
                .Entity<ProjectedHost>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<ProjectedHost>()
                .HasQueryFilter(row => row.Enabled);
        }

        private static void ConfigureSources(
            ModelBuilder model
        )
        {
            foreach (var name in s_expectedProviderNamedEntityProjection1)
            {
                var source = model.SharedTypeEntity<ProjectionSource>(name);
                source
                    .ToTable(name)
                    .HasKey(row => new
                    {
                        row.GraphId,
                        row.Id,
                    });

                source
                    .Property(row => row.Id)
                    .ValueGeneratedNever();

                source
                    .Property(row => row.Family)
                    .HasConversion<byte>();

                source
                    .Property(row => row.TypedId)
                    .HasConversion(value => value.Value, value => new ProjectionId(value));

                source
                    .HasOne(row => row.Host)
                    .WithMany()
                    .HasForeignKey(row => row.HostId)
                    .IsRequired();

                source.HasQueryFilter(row => row.Visible);
            }
        }

        private static void ConfigureProjectionGraph(
            ModelBuilder model
        )
        {
            model.HasGraph<ProjectionGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.named-entity-projection")
                    .IsDirected();

                graph.Instances<ProjectionInstance>(source => source.HasGraphKey(row => row.Id));

                foreach (var name in s_expectedProviderNamedEntityProjection1)
                {
                    graph.Nodes<ProjectionSource>(
                        name,
                        source => source
                            .HasGraphKey(row => row.GraphId)
                            .HasNodeKey(row => row.Id)
                            .WhereSource(row => row.Visible)
                            .HasEntity(row => row.Host, row => row.Projects));
                }
            });
        }

        private static void ConfigureCompositeGraph(
            ModelBuilder model
        )
        {
            var key = GraphKey.Components(
                (ProjectionKey value) => new
                {
                    value.Family,
                    value.Id,
                },
                parts => new ProjectionKey(parts.Family, parts.Id));

            model.HasGraph<CompositeProjectionGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.composite-entity-projection")
                    .IsDirected();

                graph.Instances<ProjectionInstance>(source => source.HasGraphKey(row => row.Id));

                foreach (var name in s_expectedProviderNamedEntityProjection1)
                {
                    graph.Nodes<ProjectionSource>(
                        name,
                        source => source
                            .HasGraphKey(row => row.GraphId)
                            .HasNodeKey(
                                key,
                                row => new
                                {
                                    row.Family,
                                    Id = row.TypedId,
                                })
                            .WhereSource(row => row.Visible)
                            .HasEntity(row => row.Host, row => row.Projects));
                }
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ProjectionGraph : GraphAccess<long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class CompositeProjectionGraph : GraphAccess<long, ProjectionKey>;

    private readonly record struct ProjectionId(long Value);

    private readonly record struct ProjectionKey(
        ProjectionFamily Family,
        ProjectionId Id
    );

    private enum ProjectionFamily : byte
    {
        Member,
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ProjectionInstance
    {
        public long Id { get; set; }
    }

    private sealed class ProjectionSource
    {
        public long Id { get; init; }
        public ProjectionFamily Family { get; init; }
        public ProjectionId TypedId { get; init; }
        public long GraphId { get; init; }
        public long HostId { get; init; }
        public bool Projects { get; init; }
        public bool Visible { get; init; }
        public ProjectedHost Host { get; init; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ProjectedHost
    {
        public long Id { get; set; }
        public bool Enabled { get; set; }
    }

    private sealed class HostObservation
    {
        internal bool Enabled { get; set; }
        internal int Materializations { get; private set; }

        internal void Record(
            object entity
        )
        {
            if (Enabled && entity is ProjectedHost)
            {
                Materializations++;
            }
        }
    }

    private sealed class HostObserver : IMaterializationInterceptor
    {
        // WHY: Singleton interceptor identity stays stable; mutable observations belong to each actual context.
        internal static readonly HostObserver Instance = new();

        public object InitializedInstance(
            MaterializationInterceptionData data,
            object entity
        )
        {
            if (data.Context is ProjectionContext context)
            {
                context.Observation.Record(entity);
            }

            return entity;
        }
    }
}
