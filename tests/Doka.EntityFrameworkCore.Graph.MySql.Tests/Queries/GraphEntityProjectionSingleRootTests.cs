namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks native single-root translation and detached output across named Host projections.</summary>
public sealed partial class GraphEntityProjectionSingleRootTests
{
    private static readonly string[] s_expectedStringProjectionFirstProjectionSecond =
        ["ProjectionFirst", "ProjectionSecond"];

    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">The owner of isolated native test databases.</param>
    /// <param name="output">Captures the actual native query when projection translation fails.</param>
    public GraphEntityProjectionSingleRootTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Gets the native server profiles selected for this test run.</summary>
    public static TheoryData<string> SelectedTargets => GraphDirectReadTests.SelectedTargets;

    private static HostOnlyContext HostOnly(
        NativeDatabase database
    )
    {
        using var routing = database.CreateContext();
        var services = new ServiceCollection();
        services.AddEntityFrameworkDokaMySql();

        // WHY: EF10 resolves materialization/compilation observers through the singleton
        // interceptor contract; registering IInterceptor alone does not install these callbacks.
        services.AddSingleton<ISingletonInterceptor>(NativeCommandProbe.SharedMaterialization);
        services.AddSingleton<ISingletonInterceptor>(NativeCommandProbe.SharedCompilation);
        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        try
        {
            var options = new DbContextOptionsBuilder<HostOnlyContext>();
            options
                .UseMySql(routing.Database.GetConnectionString()!, database.Target.NativeVersion)
                .AddInterceptors(database.Probe)
                .UseInternalServiceProvider(provider);

            // WHY: EF's uncached construction still checks its process-wide provider count. This
            // plain control owns native services explicitly, without Graph registration or cache roots.
            return new HostOnlyContext(options.Options, provider);
        }
        catch
        {
            provider.Dispose();

            throw;
        }
    }

    private static IQueryable<ProjectedHost> OrdinaryQuery(
        HostOnlyContext context,
        bool projectWithinSource
    )
    {
        var first = context
            .Set<ProjectionSource>("ProjectionFirst")
            .Where(row => row.GraphId == 7);

        var second = context
            .Set<ProjectionSource>("ProjectionSecond")
            .Where(row => row.GraphId == 7);

        var keys = first
            .Select(row => row.Id)
            .Concat(second.Select(row => row.Id))
            .Distinct();

        var firstProjected = first.Select(row => new HostControlSource
        {
            Original = row,
            Entity = row.Host,
        });

        var secondProjected = second.Select(row => new HostControlSource
        {
            Original = row,
            Entity = row.Host,
        });

        var firstEntities = projectWithinSource
            ? keys.Join(
                firstProjected.Where(row => row.Original.Projects),
                key => key,
                row => row.Original.Id,
                (key, row) => new HostControlResult
                {
                    Key = key,
                    Entity = row.Entity,
                })
            : keys.SelectMany(
                key => first.Where(row => row.Id == key && row.Projects),
                (key, row) => new HostControlResult
                {
                    Key = key,
                    Entity = row.Host,
                });

        var secondEntities = projectWithinSource
            ? keys.Join(
                secondProjected.Where(row => row.Original.Projects
                    && first.All(previous => previous.Id != row.Original.Id || !previous.Projects)),
                key => key,
                row => row.Original.Id,
                (key, row) => new HostControlResult
                {
                    Key = key,
                    Entity = row.Entity,
                })
            : keys.SelectMany(
                key => second.Where(row => row.Id == key
                    && row.Projects
                    && first.All(previous => previous.Id != key || !previous.Projects)),
                (key, row) => new HostControlResult
                {
                    Key = key,
                    Entity = row.Host,
                });

        return firstEntities
            .Concat(secondEntities)
            .OrderBy(_ => 0)
            .ThenBy(row => row.Key)
            .Select(row => row.Entity)
            .AsNoTracking();
    }

    private async Task<List<ProjectedHost>> CaptureFailureSqlAsync(
        NativeDatabase database,
        Func<CancellationToken, Task<List<ProjectedHost>>> read,
        CancellationToken operationCancellationToken
    )
    {
        try
        {
            return await read(operationCancellationToken);
        }
        catch
        {
            var commands = database.Probe.Commands;

            // WHY: Report one captured command snapshot without taking a new snapshot per entry.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var commandIndex = 0; commandIndex < commands.Count; commandIndex++)
            {
                var command = commands[commandIndex];
                _output.WriteLine(command.Kind + Environment.NewLine + command.Sql);
            }

            throw;
        }
    }

    private static async Task SeedAsync(
        NativeDatabase database,
        CancellationToken cancellationToken,
        bool overlappingClaim = false
    )
    {
        await using DbContext seed = overlappingClaim
            ? HostOnly(database)
            : database.CreateContext();

        seed.Add(new NativeGraphInstance { Id = 7 });
        seed.Add(new NativeGraphInstance { Id = 8 });
        seed.AddRange(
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

        seed
            .Set<ProjectionSource>("ProjectionFirst")
            .AddRange(
                Source(2, 11),
                Source(3, 33, projects: false),
                Source(4, 44, visible: false));

        seed
            .Set<ProjectionSource>("ProjectionSecond")
            .AddRange(
                Source(1, 92),
                Source(5, 55),
                Source(1, 66, graph: 8));

        if (overlappingClaim)
        {
            // WHY: Ordinary EF can isolate projection precedence without violating Graph's original-row identity.
            seed
                .Set<ProjectionSource>("ProjectionSecond")
                .Add(Source(2, 66));
        }

        await seed.SaveChangesAsync(cancellationToken);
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
        HostId = host,
        Projects = projects,
        Visible = visible,
        GraphId = graph,
    };

    private static void Configure(
        ModelBuilder model
    )
    {
        ConfigureHost(model);
        model.HasGraph<ProjectionGraph>(graph =>
        {
            graph
                .HasIdentity("native.entity.single-root")
                .IsDirected();

            graph.Instances<NativeGraphInstance>(source => source.HasGraphKey(row => row.Id));

            foreach (var name in s_expectedStringProjectionFirstProjectionSecond)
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

    private static void ConfigureHost(
        ModelBuilder model
    )
    {
        model
            .Entity<NativeGraphInstance>()
            .ToTable("NativeGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<NativeGraphInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ProjectedHost>()
            .ToTable("ProjectedHosts")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ProjectedHost>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ProjectedHost>()
            .HasQueryFilter(row => row.Enabled);

        foreach (var name in new[] { "ProjectionFirst", "ProjectionSecond" })
        {
            var source = model.SharedTypeEntity<ProjectionSource>(name);
            source
                .ToTable(name)
                .UseStorageEngine("InnoDB")
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            source
                .Property(row => row.Id)
                .ValueGeneratedNever();

            source
                .HasOne(row => row.Host)
                .WithMany()
                .HasForeignKey(row => row.HostId)
                .IsRequired();

            source.HasQueryFilter(row => row.Visible);
        }
    }

    /// <summary>Projects one Host type from independently named source populations.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ProjectionGraph : GraphAccess<long, long>;

    private sealed class ProjectionSource
    {
        public long Id { get; init; }
        public long GraphId { get; init; }
        public long HostId { get; init; }
        public bool Projects { get; init; }
        public bool Visible { get; init; }
        public ProjectedHost Host { get; init; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ProjectedHost : INativeHostEntity
    {
        public long Id { get; set; }
        public bool Enabled { get; set; }
    }

    private sealed class HostControlResult
    {
        public long Key { get; init; }
        public ProjectedHost Entity { get; init; } = null!;
    }

    private sealed class HostControlSource
    {
        public ProjectionSource Original { get; init; } = null!;
        public ProjectedHost Entity { get; init; } = null!;
    }

    private sealed class HostOnlyContext : DbContext
    {
        private ServiceProvider? _ownedProvider;

        public HostOnlyContext(
            DbContextOptions<HostOnlyContext> options,
            ServiceProvider provider
        )
            : base(options)
        {
            _ownedProvider = provider;
        }

        protected override void OnModelCreating(
            ModelBuilder model
        ) => ConfigureHost(model);

        public override void Dispose()
        {
            try
            {
                base.Dispose();
            }
            finally
            {
                // WHY: Context-scoped services must end before their explicitly owned root.
                Interlocked
                    .Exchange(ref _ownedProvider, null)
                    ?.Dispose();
            }
        }

        public override async ValueTask DisposeAsync()
        {
            try
            {
                await base.DisposeAsync();
            }
            finally
            {
                if (Interlocked.Exchange(ref _ownedProvider, null) is { } owned)
                {
                    await owned.DisposeAsync();
                }
            }
        }
    }
}
