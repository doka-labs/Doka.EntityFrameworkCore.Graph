namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

// WHY: Releasing it runs database I/O (disposing the service provider that owns the database contexts), which this code
// performs only through asynchronous APIs; a synchronous Dispose could only block on that I/O.
/// <summary>Shares compatible native roots across isolated databases until all assembly contexts have ended.</summary>
internal sealed class NativeServiceProviderOwner : IAsyncDisposable
{
    private readonly Lock _gate = new();
    private readonly Dictionary<(DbContextOptions, Action<IServiceCollection>?), ServiceProvider> _providers = [];
    private bool _disposed;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        ServiceProvider[] providers;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            providers = _providers.Values.ToArray();
            _providers.Clear();
        }

        List<Exception> failures = [];

        foreach (var provider in providers)
        {
            try
            {
                await provider.DisposeAsync();
            }
            catch (Exception error)
            {
                failures.Add(error);
            }
        }

        if (failures.Count != 0)
        {
            throw new AggregateException("Cleanup of shared native EF services failed.", failures);
        }
    }

    /// <summary>Uses actual EF option compatibility and explicit registration identity to select a root.</summary>
    internal ServiceProvider GetOrCreate(
        DbContextOptions options,
        Action<IServiceCollection>? configureServices = null
    )
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var key = (options, configureServices);

            if (_providers.TryGetValue(key, out var existing))
            {
                return existing;
            }

            var provider = Build(
                options,
                services =>
                {
                    services.Replace(ServiceDescriptor.Singleton<IModelCacheKeyFactory, NativeModelCacheKeyFactory>());
                    configureServices?.Invoke(services);
                });

            _providers.Add(key, provider);

            return provider;
        }
    }

    /// <summary>Builds actual native and extension services; callers own this independent root.</summary>
    internal static ServiceProvider Build(
        DbContextOptions options,
        Action<IServiceCollection>? configureServices = null
    )
    {
        var services = new ServiceCollection();
        services.AddEntityFrameworkDokaMySql();

        // WHY: Applying only present non-provider extensions preserves bare-provider controls and
        // custom convention plugins; standard EF model services remain intact unless explicitly replaced.
        foreach (var extension in options.Extensions)
        {
            if (!extension.Info.IsDatabaseProvider)
            {
                extension.ApplyServices(services);
            }
        }

        // WHY: Core registers singleton observers for materialization services, but query compilation
        // aggregates IInterceptor. Explicit roots need the same instances exposed under both contracts.
        foreach (var interceptor in options.FindExtension<CoreOptionsExtension>()
                ?.SingletonInterceptors
            ?? [])
        {
            services.AddSingleton<IInterceptor>(interceptor);
        }

        configureServices?.Invoke(services);

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }
}
