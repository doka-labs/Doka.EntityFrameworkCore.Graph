namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks database-owned EF roots without changing caller-controlled service replacement profiles.</summary>
public sealed class GraphFixtureServiceOwnershipTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">Owns the selected native servers and isolated databases.</param>
    public GraphFixtureServiceOwnershipTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets the native engine profiles selected for this run.</summary>
    public static TheoryData<string> SelectedTargets => GraphDirectReadTests.SelectedTargets;

    /// <summary>Concurrent compatible contexts reuse the same root and actual native model factory.</summary>
    /// <param name="target">The selected native engine profile.</param>
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task Run_ConcurrentCompatibleContexts_ShareTheOwnedServiceRoot(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        var requests = new Task<IModelCacheKeyFactory>[8];

        // Act
        for (var index = 0; index < requests.Length; index++)
        {
            requests[index] = Task.Run(

                // WHY: Task.WhenAll joins every context request before the database owner leaves this test.
                // ReSharper disable once AccessToDisposedClosure
                () => database
                    .CreateContext()
                    .GetService<IModelCacheKeyFactory>(),
                cancellationToken);
        }

        var factories = await Task.WhenAll(requests);

        // Assert
        Assert.IsType<NativeModelCacheKeyFactory>(factories[0]);

        for (var index = 1; index < factories.Length; index++)
        {
            Assert.Same(factories[0], factories[index]);
        }
    }

    /// <summary>Distinct singleton profiles cannot share roots or receive duplicate singleton observers.</summary>
    /// <param name="target">The selected native engine profile.</param>
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task GetService_SingletonProfiles_AreIsolatedAndRegisteredExactlyOnce(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        var observer = new ProfileObserver();
        await using var first = database.CreateContext(interceptor: observer);
        await using var equivalent = database.CreateContext(interceptor: observer);
        await using var different = database.CreateContext(interceptor: new ProfileObserver());
        var queryTag = "owned-observer-"
            + Guid
                .NewGuid()
                .ToString("N");

        using var observation = database.Probe.Observe();

        // Act
        var firstFactory = first.GetService<IModelCacheKeyFactory>();
        var equivalentFactory = equivalent.GetService<IModelCacheKeyFactory>();
        var differentFactory = different.GetService<IModelCacheKeyFactory>();
        var observers = first
            .GetService<IEnumerable<ISingletonInterceptor>>()
            .ToArray();

        var injected = first
            .GetService<IEnumerable<IInterceptor>>()
            .ToArray();

        var options = first
            .GetService<IDbContextOptions>()
            .FindExtension<CoreOptionsExtension>()!;

        var sql = first
            .Set<NativeNode>()
            .TagWith(queryTag)
            .ToQueryString();

        // Assert
        Assert.Same(firstFactory, equivalentFactory);
        Assert.NotSame(firstFactory, differentFactory);
        Assert.Equal(3, observers.Length);
        Assert.Same(NativeCommandProbe.SharedMaterialization, observers[0]);
        Assert.Same(NativeCommandProbe.SharedCompilation, observers[1]);
        Assert.Same(observer, observers[2]);
        Assert.Equal(1, injected.Count(value => ReferenceEquals(value, NativeCommandProbe.SharedMaterialization)));
        Assert.Equal(1, injected.Count(value => ReferenceEquals(value, NativeCommandProbe.SharedCompilation)));
        Assert.Equal(1, injected.Count(value => ReferenceEquals(value, observer)));
        Assert.Equal(1, observer.Compilations);
        Assert.Equal(1, database.Probe.QueryCompilations);
        Assert.Contains(queryTag, sql, StringComparison.Ordinal);
        Assert.Empty(options.SingletonInterceptors ?? []);
        Assert.Contains(database.Probe, options.Interceptors ?? []);
    }

    /// <summary>Custom service registrations preserve later scoped interceptors and singleton observers.</summary>
    /// <param name="target">The selected native engine profile.</param>
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task GetService_CustomServiceRoots_KeepLaterScopedInterceptors(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureOptions(
            options,
            false,
            true,
            configureServices: static services =>
                services.Replace(ServiceDescriptor.Singleton<IModelCacheKeyFactory, AlternateCacheKeyFactory>()));

        var configuredInterceptors = options.Options.FindExtension<CoreOptionsExtension>()!.Interceptors!.ToArray();
        var observer = new ScopedObserver();
        options.AddInterceptors(observer);
        await using var context = new NativeContext(options.Options);
        database.TrackContext(context);

        // Act
        var factory = context.GetService<IModelCacheKeyFactory>();
        var core = context
            .GetService<IDbContextOptions>()
            .FindExtension<CoreOptionsExtension>()!;

        var singletons = context
            .GetService<IEnumerable<ISingletonInterceptor>>()
            .ToArray();

        // Assert
        Assert.IsType<AlternateCacheKeyFactory>(factory);
        Assert.Equal(configuredInterceptors.Append(observer), core.Interceptors);
        Assert.Equal(
            [
                NativeCommandProbe.SharedMaterialization, NativeCommandProbe.SharedCompilation,
            ],
            singletons);

        Assert.Null(core.ReplacedServices);
    }

    /// <summary>Compatible databases share roots, and closing one leaves its neighbor's services alive.</summary>
    /// <param name="target">The selected native engine profile.</param>
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task DisposeAsync_CompatibleDatabases_ShareRootsWithoutSharingContextLifetimes(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var first = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var second = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var firstContext = first.CreateContext();
        await using var secondContext = second.CreateContext();
        var firstFactory = firstContext.GetService<IModelCacheKeyFactory>();
        var secondFactory = secondContext.GetService<IModelCacheKeyFactory>();

        // Act
        // WHY: Dispose the first database owner before proving the second context still retains the shared model
        // services.
        // ReSharper disable once DisposeOnUsingVariable
        await first.DisposeAsync();
        var survivingFactory = secondContext.GetService<IModelCacheKeyFactory>();
        var survivingModel = secondContext.Model;

        // Assert
        Assert.Same(firstFactory, secondFactory);
        Assert.Same(secondFactory, survivingFactory);
        Assert.NotEmpty(survivingModel.GetEntityTypes());
        Assert.Throws<ObjectDisposedException>(() => firstContext.Model);
    }

    /// <summary>Closing the database rejects later context creation after disposing its contexts.</summary>
    /// <param name="target">The selected native engine profile.</param>
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task DisposeAsync_DisposedDatabase_RejectsContextCreation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        var context = database.CreateContext();
        _ = context.GetService<IModelCacheKeyFactory>();

        // Act
        // WHY: Dispose the database owner before asserting rejection by both its context factory and existing
        // context.
        // ReSharper disable once DisposeOnUsingVariable
        await database.DisposeAsync();

        // Assert
        Assert.Throws<ObjectDisposedException>(() => database.CreateContext());
        Assert.Throws<ObjectDisposedException>(() => context.Model);
    }

    /// <summary>Supplies a distinct singleton identity without altering native query expressions.</summary>
    private sealed class ProfileObserver : IQueryExpressionInterceptor
    {
        private int _compilations;

        /// <summary>Gets actual compilation callbacks, including dispatch through the scoped aggregate.</summary>
        internal int Compilations => Volatile.Read(ref _compilations);

        /// <inheritdoc />
        public Expression QueryCompilationStarting(
            Expression queryExpression,
            QueryExpressionEventData eventData
        )
        {
            Interlocked.Increment(ref _compilations);

            return queryExpression;
        }
    }

    /// <summary>Supplies an actual service replacement without requiring model construction.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class AlternateCacheKeyFactory : IModelCacheKeyFactory
    {
        /// <summary>Creates the actual DI-selected replacement.</summary>
        public AlternateCacheKeyFactory() { }

        /// <inheritdoc />
        public object Create(
            DbContext context,
            bool designTime
        ) => (context.GetType(), designTime);
    }

    /// <summary>Supplies one ordinary callback whose placement remains controlled by the caller.</summary>
    private sealed class ScopedObserver : DbCommandInterceptor { }
}
