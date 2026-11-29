namespace Doka.Graph.Providers.Tests;

/// <summary>Measures a real large native PostgreSQL graph through the public operation surface.</summary>
[Collection(GraphScalabilityIsolation.Name)]
public sealed class ProviderScalabilityTests
{
    private static readonly string[] s_expectedProviderScalability1 = ["neighbor-continued", "neighbor-first"];
    private readonly ProviderDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public ProviderScalabilityTests(
        ProviderDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Selects only actual PostgreSQL profiles for exact native plan diagnostics.</summary>
    public static TheoryData<string> ExplainTargets
    {
        get
        {
            var targets = new TheoryData<string>();
            var selected = ProviderTarget.Selected();

            // WHY: Scan the indexed target selection in order when choosing the available PostgreSQL cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < selected.Count; index++)
            {
                if (selected[index].IsPostgres)
                {
                    targets.Add(selected[index].Alias);
                }
            }

            return targets;
        }
    }

    /// <summary>Uses the selected PostgreSQL engines and both source representations at growing populations.</summary>
    public static TheoryData<string, bool, int> Cases
    {
        get
        {
            var cases = new TheoryData<string, bool, int>();
            var targets = ProviderTarget.Selected();

            // WHY: Scan the indexed target selection while expanding only PostgreSQL workload cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                if (!targets[index].IsPostgres)
                {
                    continue;
                }

                cases.Add(targets[index].Alias, false, 10_000);
                cases.Add(targets[index].Alias, true, 10_000);
                cases.Add(targets[index].Alias, false, 100_000);
                cases.Add(targets[index].Alias, true, 100_000);
            }

            return cases;
        }
    }

    /// <summary>
    /// Explains exact first/continued adjacency source batches before their native roots are released.
    /// </summary>
    [Theory(SkipTestWithoutData = true, Explicit = true)]
    [Trait("Lane", "Load")]
    [MemberData(nameof(ExplainTargets))]
    public async Task LongCountAsync_Adjacency100K_ReportsNativeFirstAndContinuedBatchPlans(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var services = new ScaleServices();
        var capture = false;
        var explain = new GraphSourceExplainObserver(
            "EXPLAIN (FORMAT JSON) ",
            JsonValueKind.Array,
            command =>
            {
                // WHY: The observer reads the live capture gate; it is armed only after awaited setup has completed.
                // ReSharper disable once AccessToModifiedClosure
                if (!capture
                    || !command
                        .CommandText
                        .TrimStart()
                        .StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase)
                    || !command.CommandText.Contains("\"ScaleEdges\"", StringComparison.Ordinal)
                    || !command.CommandText.Contains("\"ScaleNodes\"", StringComparison.Ordinal)
                    || !command.CommandText.Contains("\"Sequence\"", StringComparison.Ordinal))
                {
                    return null;
                }

                for (var index = 0; index < command.Parameters.Count; index++)
                {
                    if (command.Parameters[index].Value is long and > 128)
                    {
                        return "neighbor-continued";
                    }
                }

                return "neighbor-first";
            },
            static parameter => (parameter as NpgsqlParameter)?.NpgsqlDbType.ToString(),
            static _ => null);

        await using var host = database.CreateContext<ScaleContext>(options =>

            // WHY: CreateContext invokes this factory synchronously before the captured owner leaves its using scope.
            // ReSharper disable once AccessToDisposedClosure
            services.CreateContext(options, adjacency: true, explain));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await GraphScalabilityWorkload.SeedAsync(host, 100_000, postgres: true, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var graph = host
            .Graph<GraphScalabilityAccess>()
            .InGraph(1L)
            .Structural();

        await graph
            .Maintenance()
            .RebuildAsync(cancellationToken);

        var columns = await CatalogRowsAsync(
            host,
            """
            SELECT table_name,column_name,data_type,udt_name
            FROM information_schema.columns
            WHERE table_schema=current_schema() AND table_name IN
            ('ScaleEdges','ScaleAdjMultiArc','ScaleAdjMultiOwner')
            ORDER BY table_name,ordinal_position
            """,
            cancellationToken);

        var indexes = await CatalogRowsAsync(
            host,
            """
            SELECT tablename,indexname,indexdef
            FROM pg_indexes
            WHERE schemaname=current_schema() AND tablename IN
            ('ScaleEdges','ScaleAdjMultiArc','ScaleAdjMultiOwner')
            ORDER BY tablename,indexname
            """,
            cancellationToken);

        var mapped = host
            .Model
            .GetEntityTypes()
            .Where(entity => entity.GetTableName()
                is "ScaleEdges" or "ScaleAdjMultiArc" or "ScaleAdjMultiOwner")
            .SelectMany(entity => entity
                .GetProperties()
                .Select(property => new
                {
                    Table = entity.GetTableName(),
                    Property = property.Name,
                    ClrType = property.ClrType.FullName,
                    StoreType = property.GetColumnType(),
                }))
            .ToArray();

        capture = true;

        // Act
        long count;

        try
        {
            count = await graph
                .IncomingNeighborsOf(5L)
                .LongCountAsync(cancellationToken);
        }
        catch
        {
            EmitPlans();

            throw;
        }

        var plans = explain.Diagnostics;
        EmitPlans();

        // Assert
        Assert.Equal(99_998L, count);
        Assert.Equal(
            s_expectedProviderScalability1,
            plans
                .Select(plan => plan.Shape)
                .OrderBy(shape => shape, StringComparer.Ordinal));

        Assert.All(
            plans,
            plan =>
            {
                Assert.NotNull(plan.Json);
                Assert.Null(plan.NativeError);
                Assert.Null(plan.DiagnosticError);
                Assert.Matches("SELECT count\\(\\*\\)\\s+FROM \\\"ScaleAdjMultiArc\\\"", plan.Sql);
                Assert.Matches("SELECT count\\(\\*\\)\\s+FROM \\\"ScaleAdjMultiOwner\\\"", plan.Sql);
            });

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());

        void EmitPlans()
        {
            try
            {
                _output.WriteLine(
                    "GRAPH_SCALABILITY_PLAN "
                    + JsonSerializer.Serialize(
                        new
                        {
                            Target = target,
                            Layout = "adjacency",
                            Edges = 100_000,
                            Plans = explain.Diagnostics,
                            Columns = columns,
                            Indexes = indexes,
                            Model = mapped,
                            MeasurementBoundary = "dedicated diagnostic rerun; "
                                + "EXPLAIN commands are absent from measured workloads",
                        }));
            }
            catch (Exception)
            {
                // WHY: Diagnostic output must not replace the original native execution failure.
            }
        }
    }

    /// <summary>Reads only fixed fixture catalog statements on the same native diagnostic transaction.</summary>
    private static async Task<IReadOnlyList<string[]>> CatalogRowsAsync(
        DbContext host,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        var rows = new List<string[]>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            var row = new string[reader.FieldCount];

            for (var index = 0; index < row.Length; index++)
            {
                row[index] = reader.GetString(index);
            }

            rows.Add(row);
        }

        return rows;
    }

    /// <summary>Preserves the model-key and observer contracts inside the fixture-owned native service root.</summary>
    /// <param name="target">The selected real PostgreSQL profile.</param>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(ExplainTargets))]
    public async Task GetService_OwnedServices_ReuseEqualModelsAndSeparateDirectFromAdjacency(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var services = new ScaleServices();
        var observer = new FailedCommandCapture();
        DbContextOptions<ScaleContext>? configured = null;
        await using var first = database.CreateContext<ScaleContext>(options =>
        {
            configured = options;

            // WHY: CreateContext invokes this factory synchronously before the captured owner leaves its using scope.
            // ReSharper disable once AccessToDisposedClosure
            return services.CreateContext(options, adjacency: true, observer);
        });

        await using var direct = database.CreateContext<ScaleContext>(options =>

            // WHY: CreateContext invokes this factory synchronously before the captured owner leaves its using scope.
            // ReSharper disable once AccessToDisposedClosure
            services.CreateContext(options, adjacency: false, observer));

        await using var repeated = database.CreateContext<ScaleContext>(options =>

            // WHY: CreateContext invokes this factory synchronously before the captured owner leaves its using scope.
            // ReSharper disable once AccessToDisposedClosure
            services.CreateContext(options, adjacency: true, observer));

        // Act
        var firstModel = first.Model;
        var directModel = direct.Model;
        var repeatedModel = repeated.Model;
        var installed = first.GetService<IDbContextOptions>();
        var installedInterceptors = installed.FindExtension<CoreOptionsExtension>()
                ?.Interceptors
            ?? Array.Empty<IInterceptor>();

        // Assert
        Assert.NotNull(configured);
        Assert.IsType<ScaleModelKey>(first.GetService<IModelCacheKeyFactory>());
        Assert.Same(first.GetService<IModelCacheKeyFactory>(), direct.GetService<IModelCacheKeyFactory>());
        Assert.Same(firstModel, repeatedModel);
        Assert.NotSame(firstModel, directModel);
        Assert.Contains(firstModel.GetEntityTypes(), entity => entity.GetTableName() == "ScaleAdjScope");
        Assert.DoesNotContain(
            directModel.GetEntityTypes(),
            entity => entity
                .GetTableName()
                ?.StartsWith("ScaleAdj", StringComparison.Ordinal) is true);

        Assert.Same(
            configured.Extensions.Single(extension => extension.Info.IsDatabaseProvider),
            installed.Extensions.Single(extension => extension.Info.IsDatabaseProvider));

        // WHY: These fixture-owned EF options hold repeatable interceptor data; first verify the added observer.
        // ReSharper disable once PossibleMultipleEnumeration
        Assert.Contains(installedInterceptors, interceptor => ReferenceEquals(interceptor, observer));
        Assert.All(
            configured.FindExtension<CoreOptionsExtension>()
                ?.Interceptors
            ?? Array.Empty<IInterceptor>(),
            interceptor => Assert.Contains(

                // WHY: Re-read the same immutable options data to verify every original interceptor was retained.
                // ReSharper disable once PossibleMultipleEnumeration
                installedInterceptors,
                candidate => ReferenceEquals(candidate, interceptor)));
    }

    /// <summary>Separates authoritative setup and public rebuild from read, local-write and Host-save costs.</summary>
    [Theory(SkipTestWithoutData = true, Explicit = true)]
    [Trait("Lane", "Load")]
    [MemberData(nameof(Cases))]
    public async Task SeedAsync_LargeGraph_ReportsNativeReadLocalMutationAndHostSave(
        string target,
        bool adjacency,
        int edges
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var services = new ScaleServices();
        await using var native = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
        var failures = new FailedCommandCapture();
        await using var host = database.CreateContext<ScaleContext>(
            options =>

                // WHY: CreateContext invokes this factory synchronously before the captured owner leaves its using
                // scope.
                // ReSharper disable once AccessToDisposedClosure
                services.CreateContext(options, adjacency, failures),
            sharedConnection: native.Connection);

        await host.Database.EnsureCreatedAsync(cancellationToken);
        var nativeBeforeSeed = native.Capture();
        var stages = new List<GraphScaleStage>();

        // Act
        await GraphScalabilityWorkload.SeedAsync(host, edges, postgres: true, cancellationToken);
        var seedNative = native
            .Capture()
            .Since(nativeBeforeSeed);

        GraphScaleOutcome result;

        try
        {
            result = await GraphScalabilityWorkload.ExecuteAsync(
                host,
                edges,
                adjacency,
                ProviderTarget.MutationIsolation,
                _ => Task.FromResult<IReadOnlyDictionary<string, long>>(Snapshot(native)),
                stages,
                cancellationToken,
                stage => _output.WriteLine(
                    "GRAPH_SCALABILITY_STAGE "
                    + JsonSerializer.Serialize(stage)));
        }
        catch
        {
            try
            {
                _output.WriteLine(
                    "GRAPH_SCALABILITY_FAILED "
                    + JsonSerializer.Serialize(
                        new
                        {
                            Target = target,
                            Layout = adjacency
                                ? "adjacency"
                                : "direct",
                            Edges = edges,
                            CompletedStages = stages,
                        }));

                _output.WriteLine("GRAPH_SCALABILITY_FAILED_SQL " + failures.LastSql);
            }
            catch (Exception)
            {
                // WHY: A diagnostic sink must not replace the original native execution failure.
            }

            throw;
        }

        _output.WriteLine(
            "GRAPH_SCALABILITY "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Layout = adjacency
                        ? "adjacency"
                        : "direct",
                    Edges = edges,
                    Nodes = edges + 4,
                    Shape = "same-instance foreground chain and high-degree membership star",
                    SeedNative = seedNative,
                    Stages = stages,
                    Result = result,
                    ReadWarmthBoundary = "cold-read is the first workload read after model/schema/seed/rebuild; "
                        + "it is not a cold process, EF model or server buffer cache",
                    ObservationBoundary = "native shared-connection commands; no SQL or payload retained",
                }));

        // Assert
        GraphScalabilityScenario.AssertOutcome(result, edges);
        Assert.All(stages, stage => Assert.True(stage.Native["Starts"] > 0));
        Assert.All(stages, stage => Assert.Equal(stage.Native["Starts"], stage.Native["Stops"]));
        Assert.All(stages, stage => Assert.Equal(0L, stage.Native["Failures"]));
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private static Dictionary<string, long> Snapshot(
        ProviderNativeCommandProbe native
    )
    {
        var sample = native.Capture();

        return new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["Starts"] = sample.Starts,
            ["Stops"] = sample.Stops ?? throw new InvalidOperationException("PostgreSQL completion metric is absent."),
            ["Failures"] = sample.Failures
                ?? throw new InvalidOperationException("PostgreSQL failure metric is absent."),
            ["BytesRead"] = sample.ProtocolBytesRead
                ?? throw new InvalidOperationException("PostgreSQL read-byte metric is absent."),
            ["BytesWritten"] = sample.ProtocolBytesWritten
                ?? throw new InvalidOperationException("PostgreSQL written-byte metric is absent."),
        };
    }

    /// <summary>Retains only the failed artificial-fixture command, without parameters or connection data.</summary>
    private sealed class FailedCommandCapture : DbCommandInterceptor
    {
        internal string? LastSql { get; private set; }

        /// <inheritdoc />
        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            LastSql = command.CommandText;

            return Task.CompletedTask;
        }
    }

    /// <summary>Owns compatible native/Graph services for one isolated scale fixture.</summary>
    private sealed class ScaleServices : IAsyncDisposable
    {
        private int _disposed;
        private ServiceProvider? _provider;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            if (Interlocked.Exchange(ref _provider, null) is { } provider)
            {
                // WHY: The using order ends all contexts and native observers before this root.
                await provider.DisposeAsync();
            }
        }

        internal ScaleContext CreateContext(
            DbContextOptions<ScaleContext> options,
            bool adjacency,
            IInterceptor observer
        )
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            var provider = _provider ??= CreateProvider(options);

            return new ScaleContext(
                new DbContextOptionsBuilder<ScaleContext>(options)
                    .UseInternalServiceProvider(provider)
                    .AddInterceptors(observer)
                    .Options,
                adjacency);
        }

        private static ServiceProvider CreateProvider(
            DbContextOptions<ScaleContext> options
        )
        {
            var services = new ServiceCollection();
            services.AddEntityFrameworkNpgsql();

            foreach (var extension in options.Extensions)
            {
                if (!extension.Info.IsDatabaseProvider)
                {
                    extension.ApplyServices(services);
                }
            }

            // WHY: Scale shapes need their own model key, but an options-side replacement adds
            // another automatic root per native-version profile to EF's process-wide cache. This
            // fixture owns the native/Graph root and all of its model-cache state explicitly.
            services.Replace(ServiceDescriptor.Singleton<IModelCacheKeyFactory, ScaleModelKey>());

            return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        }
    }

    private sealed class ScaleContext : DbContext
    {
        public ScaleContext(
            DbContextOptions<ScaleContext> options,
            bool adjacency
        )
            : base(options)
        {
            Adjacency = adjacency;
        }

        internal bool Adjacency { get; }

        protected override void OnModelCreating(
            ModelBuilder model
        ) => GraphScalabilityWorkload.Configure(model, Adjacency);
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ScaleModelKey : IModelCacheKeyFactory
    {
        public object Create(
            DbContext context,
            bool designTime
        ) => context is ScaleContext scale
            ? (context.GetType(), scale.Adjacency, designTime)
            : (context.GetType(), designTime);
    }
}
