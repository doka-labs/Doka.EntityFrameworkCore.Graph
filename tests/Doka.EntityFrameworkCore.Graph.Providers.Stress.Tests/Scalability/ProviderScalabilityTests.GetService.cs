namespace Doka.Graph.Providers.Stress.Tests;

public sealed partial class ProviderScalabilityTests
{
    /// <summary>Preserves the model-key and observer contracts inside the fixture-owned native service root.</summary>
    /// <param name="target">The selected real PostgreSQL profile.</param>
    [Theory(Explicit = true, SkipTestWithoutData = true)]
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
        var installed = first.GetService<IDbContextOptions>();
        var installedInterceptors = installed.FindExtension<CoreOptionsExtension>()
                ?.Interceptors
            ?? Array.Empty<IInterceptor>();

        // Assert
        Assert.NotNull(configured);
        Assert.IsType<ScaleModelKey>(first.GetService<IModelCacheKeyFactory>());
        Assert.Same(first.GetService<IModelCacheKeyFactory>(), direct.GetService<IModelCacheKeyFactory>());

        // WHY: EF builds one model per model cache key; the instance can still differ because EF skips storing a
        // model in its size-limited memory cache when the cache is full, so the key states the shared model.
        var keys = first.GetService<IModelCacheKeyFactory>();
        Assert.Equal(keys.Create(first, designTime: false), keys.Create(repeated, designTime: false));
        Assert.NotEqual(keys.Create(first, designTime: false), keys.Create(direct, designTime: false));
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
}
