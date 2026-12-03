namespace Doka.Graph.Providers.Tests;

/// <summary>Exercises native registration receipts and context-local budget policy through public APIs.</summary>
public sealed class ProviderRegistrationTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderRegistrationTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Preserves the native builder and the existing registration on repeated parameterless calls.</summary>
    [Theory]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    [InlineData("sqlserver")]
    public void Configure_RepeatedRegistration_PreservesTheNativeBuilderAndOptionsReceipt(
        string provider
    )
    {
        // Arrange
        var options = new DbContextOptionsBuilder<ProviderContext>();
        object? firstBuilder = null;
        object? repeatedBuilder = null;
        IDbContextOptionsExtension? original = null;

        // Act
        Configure(
            options,
            provider,
            register =>
            {
                firstBuilder = register(graph => graph.QueryDefaults(
                    new GraphQueryOptions { MaxExaminedTransitions = 10 }));

                original = GraphExtension(options.Options);
                register(null);
                repeatedBuilder = register(null);
            });

        var current = GraphExtension(options.Options);

        // Assert
        Assert.Same(firstBuilder, repeatedBuilder);
        Assert.Same(original, current);
        Assert.Single(options.Options.Extensions, extension => extension.Info.LogFragment == "using Graphs ");
    }

    /// <summary>A failed first callback cannot leave a partially configured graph registration behind.</summary>
    [Theory]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    [InlineData("sqlserver")]
    public void Configure_FailedFirstRegistration_DoesNotPublishGraphOptions(
        string provider
    )
    {
        // Arrange
        var options = new DbContextOptionsBuilder<ProviderContext>();
        var expected = new InvalidOperationException("initial registration failed");
        Exception? failure = null;

        // Act
        Configure(
            options,
            provider,
            register => failure = Record.Exception(() => register(graph =>
            {
                graph.QueryLimits(new GraphQueryOptions { MaxRetainedSearchStates = 10 });
                throw expected;
            })));

        // Assert
        Assert.Same(expected, failure);
        Assert.DoesNotContain(
            options.Options.Extensions,
            extension =>
                extension.Info.LogFragment == "using Graphs ");
    }

    /// <summary>Preserves the service profile across overlays and leaves failed callbacks unpublished.</summary>
    [Theory]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    [InlineData("sqlserver")]
    public void Configure_OverlayPublication_IsAtomicWhenALaterCallbackThrows(
        string provider
    )
    {
        // Arrange
        var options = new DbContextOptionsBuilder<ProviderContext>();
        var expected = new InvalidOperationException("registration callback failed");
        IDbContextOptionsExtension? initial = null;
        IDbContextOptionsExtension? overlaid = null;
        Exception? failure = null;

        // Act
        Configure(
            options,
            provider,
            register =>
            {
                register(graph => graph.QueryDefaults(new GraphQueryOptions { MaxExaminedTransitions = 10 }));
                initial = GraphExtension(options.Options);
                register(graph => graph.QueryLimits(new GraphQueryOptions { MaxRetainedSearchStates = 50 }));
                overlaid = GraphExtension(options.Options);
                failure = Record.Exception(() => register(graph =>
                {
                    graph.QueryDefaults(new GraphQueryOptions { MaxExaminedTransitions = 0 });
                    throw expected;
                }));
            });

        var current = GraphExtension(options.Options);

        // Assert
        Assert.Same(expected, failure);
        Assert.NotSame(initial, overlaid);
        Assert.Same(overlaid, current);
        Assert.True(initial!.Info.ShouldUseSameServiceProvider(overlaid!.Info));
        Assert.Equal(initial.Info.GetServiceProviderHashCode(), overlaid.Info.GetServiceProviderHashCode());
    }

    /// <summary>Rejects every negative budget dimension without replacing previously valid native settings.</summary>
    [Theory]
    [InlineData("postgres", 0, false)]
    [InlineData("postgres", 1, false)]
    [InlineData("postgres", 2, false)]
    [InlineData("postgres", 0, true)]
    [InlineData("postgres", 1, true)]
    [InlineData("postgres", 2, true)]
    [InlineData("sqlite", 0, false)]
    [InlineData("sqlite", 1, false)]
    [InlineData("sqlite", 2, false)]
    [InlineData("sqlite", 0, true)]
    [InlineData("sqlite", 1, true)]
    [InlineData("sqlite", 2, true)]
    [InlineData("sqlserver", 0, false)]
    [InlineData("sqlserver", 1, false)]
    [InlineData("sqlserver", 2, false)]
    [InlineData("sqlserver", 0, true)]
    [InlineData("sqlserver", 1, true)]
    [InlineData("sqlserver", 2, true)]
    public void Configure_NegativeBudget_DoesNotPublishAPartialOverlay(
        string provider,
        int dimension,
        bool hardLimit
    )
    {
        // Arrange
        var options = new DbContextOptionsBuilder<ProviderContext>();
        var invalid = dimension switch
        {
            0 => new GraphQueryOptions { MaxElapsedTime = TimeSpan.FromTicks(-1) },
            1 => new GraphQueryOptions { MaxExaminedTransitions = -1 },
            _ => new GraphQueryOptions { MaxRetainedSearchStates = -1 },
        };

        IDbContextOptionsExtension? original = null;
        Exception? failure = null;

        // Act
        Configure(
            options,
            provider,
            register =>
            {
                register(null);
                original = GraphExtension(options.Options);
                failure = Record.Exception(() => register(graph =>
                {
                    graph.QueryDefaults(new GraphQueryOptions { MaxExaminedTransitions = 7 });

                    if (hardLimit)
                    {
                        graph.QueryLimits(invalid);
                    }
                    else
                    {
                        graph.QueryDefaults(invalid);
                    }
                }));
            });

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(failure);
        Assert.Same(original, GraphExtension(options.Options));
    }

    /// <summary>Shares the actual EF model while retaining each Host's overlaid defaults and hard ceilings.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ShortestAsync_SharedModel_KeepsContextLocalDefaultsAndLimits(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using (var seed = database.CreateContext())
        {
            await ProviderSeed.InitializeAsync(seed, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        }

        await using var restricted = database.CreateContext(graph => graph
            .QueryDefaults(
                new GraphQueryOptions
                {
                    MaxElapsedTime = TimeSpan.FromMinutes(5),
                    MaxRetainedSearchStates = 200_000,
                    MaxExaminedTransitions = 100,
                })
            .QueryDefaults(new GraphQueryOptions { MaxExaminedTransitions = 50 })
            .QueryLimits(new GraphQueryOptions { MaxExaminedTransitions = 0 }));

        await using var unrestricted = database.CreateContext();
        await using var restrictedView = await restricted.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var query = ProviderSeed
            .Scope(restricted)
            .WithQueryOptions(
                new GraphQueryOptions { MaxExaminedTransitions = 1_000 })
            .PathsBetween(1, 4);

        // Act
        var failure = await Record.ExceptionAsync(() => query.ShortestAsync(cancellationToken));
        var retainedRestrictedView = ReferenceEquals(restrictedView, restricted.Database.CurrentTransaction);

        // WHY: SQLite's ordinary Serializable transaction reserves its writer slot immediately.
        // Context-local policy sharing does not require two simultaneous native writer reservations.
        // ReSharper disable once DisposeOnUsingVariable
        await restrictedView.DisposeAsync();
        await using var unrestrictedView = await unrestricted.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var successful = await ProviderSeed
            .Scope(unrestricted)
            .PathsBetween(1, 4)
            .ShortestAsync(cancellationToken);

        // Assert
        var budget = Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Equal(GraphBudgetKind.ExaminedTransitions, budget.Budget);
        Assert.Equal(0, budget.EffectiveLimits.MaxExaminedTransitions);
        Assert.Equal(200_000, budget.EffectiveLimits.MaxRetainedSearchStates);
        Assert.Equal(TimeSpan.FromMinutes(5), budget.EffectiveLimits.MaxElapsedTime);

        // WHY: EF builds one model per model cache key; the instance can still differ because EF skips storing a
        // model in its size-limited memory cache when the cache is full, so the key states the shared model.
        Assert.Equal(
            restricted
                .GetService<IModelCacheKeyFactory>()
                .Create(restricted, designTime: false),
            unrestricted
                .GetService<IModelCacheKeyFactory>()
                .Create(unrestricted, designTime: false));

        Assert.Equal(
            11L,
            Assert.Single(successful.Path!)
                .Edge.Key);

        Assert.True(retainedRestrictedView);
        Assert.Same(unrestrictedView, unrestricted.Database.CurrentTransaction);
    }

    private static IDbContextOptionsExtension GraphExtension(
        DbContextOptions options
    ) => options.Extensions.Single(extension => extension.Info.LogFragment == "using Graphs ");

    private static void Configure(
        DbContextOptionsBuilder<ProviderContext> options,
        string provider,
        Action<Func<Action<GraphOptionsBuilder>?, object>> configure
    )
    {
        switch (provider)
        {
            case "postgres":
                options.UseNpgsql(
                    "Host=127.0.0.1;Database=offline;Username=offline",
                    native =>
                        configure(callback => callback is null
                            ? native.UseGraphs()
                            : native.UseGraphs(callback)));

                break;
            case "sqlite":
                options.UseSqlite(
                    "Data Source=:memory:",
                    native =>
                        configure(callback => callback is null
                            ? native.UseGraphs()
                            : native.UseGraphs(callback)));

                break;
            case "sqlserver":
                options.UseSqlServer(
                    "Server=127.0.0.1;Database=offline;Integrated Security=true",
                    native =>
                        configure(callback => callback is null
                            ? native.UseGraphs()
                            : native.UseGraphs(callback)));

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(provider));
        }
    }
}
