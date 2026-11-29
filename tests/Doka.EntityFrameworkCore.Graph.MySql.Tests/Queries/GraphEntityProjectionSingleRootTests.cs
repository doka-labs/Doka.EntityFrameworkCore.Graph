namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks native single-root translation and detached output across named Host projections.</summary>
public sealed class GraphEntityProjectionSingleRootTests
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

    /// <summary>Checks provider-family query composition through the actual compiler without connection IO.</summary>
    /// <param name="mariaDb">Whether the compiler uses the preserved MariaDB query route.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectNodeEntities_NativeCompiler_KeepsOneMySqlResultRootAroundNamedHostProjectionBranches(
        bool mariaDb
    )
    {
        // Arrange
        var version = mariaDb
            ? MySqlServerVersion.MariaDb(new Version(12, 3, 3))
            : MySqlServerVersion.MySql(new Version(8, 4, 13));

        var options = new DbContextOptionsBuilder<NativeContext>()
            .UseMySql(
                "Server=localhost;Database=graph_entity_translation;User ID=unused",
                version,
                provider => provider.UseGraphs())
            .ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>()
            .AddInterceptors(new GraphReferenceTestContexts.ReferenceConnectionGuard())
            .Options;

        using var context = new NativeContext(options) { Configuration = Configure };
        var scope = context
            .Graph<ProjectionGraph>()
            .InGraph(7)
            .Structural();

        var binding = new GraphExecutionBinding<long>(scope.Binding, scope.Reference, null);
        var request = new GraphSetRequest<long, long, SimpleEdgeKey<long>>(
            binding,
            GraphSetKind.Nodes,
            [],
            null,
            false,
            true,
            [],
            [],
            [],
            []);

        var metadata = scope.Binding.Descriptor.Workset.RequireResult(scope.Binding.Descriptor);
        var raw = context
            .Set<Dictionary<string, object>>(metadata.Name)
            .FromSqlRaw("SELECT * FROM `single_entity_result_temp`")
            .AsNoTracking();

        Expression<Func<Dictionary<string, object>, long>> key = row => EF.Property<long>(row, "K0");
        var nodes = GraphQueryRelation.Create(
            raw,
            row => new NodeReference<long, long>(scope.Reference, EF.Property<long>(row, "K0")),
            [new GraphQueryOrder(key, false)]);

        // Act
        var projected = binding
            .ResolveExecutor()
            .SelectNodeEntities<long, long, SimpleEdgeKey<long>, ProjectedHost>(request, nodes);

        var ordered = projected.WithRaw(GraphQueryRelation.ApplyOrder(projected.Raw, projected.RawOrder));
        var sql = ordered.Query.ToQueryString();
        _output.WriteLine(sql);

        // Assert
        Assert.Equal(
            mariaDb
                ? 2
                : 1,
            Regex.Count(
                sql,
                "FROM `single_entity_result_temp`",
                RegexOptions.CultureInvariant));

        Assert.Contains("UNION ALL", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ProjectionFirst", sql, StringComparison.Ordinal);
        Assert.Contains("ProjectionSecond", sql, StringComparison.Ordinal);
        Assert.Contains("ORDER BY", sql, StringComparison.OrdinalIgnoreCase);

        if (!mariaDb)
        {
            Assert.Contains("LATERAL", sql, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    /// <summary>Checks filtered named projections, graph identity ordering and detached native Host output.</summary>
    /// <param name="target">The selected native server profile.</param>
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task CaptureFailureSqlAsync_NamedHostProjections_KeepNativeFiltersHiddenKeyOrderAndDetachedEntities(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<ProjectionGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var entities = await CaptureFailureSqlAsync(
            database,
            operationCancellationToken => scope
                .Nodes
                .SelectEntities<ProjectedHost>()
                .OrderBy(_ => 0)
                .ToListAsync(operationCancellationToken),
            operationCancellationToken: cancellationToken);

        // Assert
        Assert.Equal(new long[] { 92, 11 }, entities.Select(entity => entity.Id));
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(2, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);

        if (!context.Database.IsMariaDb())
        {
            var tables = database
                .Probe
                .Commands
                .Select(command => Regex.Match(
                    command.Sql,
                    "^CREATE TEMPORARY TABLE (?<table>`[^`]+`)",
                    RegexOptions.CultureInvariant))
                .Where(match => match.Success)
                .Select(match => match.Groups["table"].Value)
                .ToArray();

            Assert.NotEmpty(tables);

            // WHY: The native output envelope does not retain EF tags; actual Host/result roots identify this read.
            var output = Assert.Single(
                database.Probe.Commands,
                command => command.Kind == "reader"
                    && command.Sql.Contains("`ProjectedHosts`", StringComparison.Ordinal)
                    && command.Sql.Contains("LATERAL", StringComparison.OrdinalIgnoreCase)
                    && tables.Any(table => command.Sql.Contains(table, StringComparison.Ordinal)));

            Assert.Contains(tables, table => output.Sql.Contains(table, StringComparison.Ordinal));
            Assert.All(
                tables,
                table => Assert.InRange(
                    Regex.Count(
                        output.Sql,
                        Regex.Escape(table),
                        RegexOptions.CultureInvariant),
                    0,
                    1));

            Assert.Contains("LATERAL", output.Sql, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Retains the isolated provider alias defect without treating it as a Graph query failure.</summary>
    /// <param name="target">The selected native server profile.</param>
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_OrdinaryEf_ControlRecordsTheNativeMariaDbNavigationAliasDefect(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken, overlappingClaim: true);
        await using var context = HostOnly(database);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = OrdinaryQuery(context, projectWithinSource: false);
        _output.WriteLine(query.ToQueryString());
        using var observation = database.Probe.Observe();
        List<ProjectedHost>? entities = null;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            entities = await query.ToListAsync(cancellationToken);
        });

        // Assert
        if (database.Target.IsMariaDb)
        {
            // WHY: This ordinary EF negative control keeps the independently reproduced provider defect visible.
            var native = Assert.IsType<MySqlException>(failure);
            Assert.Equal(1054, native.Number);
            Assert.Contains("HostId", native.Message, StringComparison.Ordinal);
            Assert.Null(entities);
            Assert.Equal(0, database.Probe.HostMaterializations);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(
                new long[] { 92, 11 },
                Assert
                    .IsType<List<ProjectedHost>>(entities)
                    .Select(entity => entity.Id));

            Assert.Equal(2, database.Probe.HostMaterializations);
        }

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Qualifies source-owned Host projections through plain EF without any Graph registration.</summary>
    /// <param name="target">The selected native server profile.</param>
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task CaptureFailureSqlAsync_OrdinaryEfSourceOwnedNavigationProjection_PreservesFiltersOrderAndEntities(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken, overlappingClaim: true);
        await using var context = HostOnly(database);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = OrdinaryQuery(context, projectWithinSource: true);
        _output.WriteLine(query.ToQueryString());
        using var observation = database.Probe.Observe();

        // Act
        var entities = await CaptureFailureSqlAsync(
            database,
            query.ToListAsync,
            operationCancellationToken: cancellationToken);

        // Assert
        Assert.Equal(new long[] { 92, 11 }, entities.Select(entity => entity.Id));
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(2, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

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
                    && !first.Any(previous => previous.Id == row.Original.Id && previous.Projects)),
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
                    && !first.Any(previous => previous.Id == key && previous.Projects)),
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
