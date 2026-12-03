namespace Doka.Graph.Providers.Stress.Tests;

public sealed partial class ProviderScalabilityTests
{
    // WHY: Releasing it runs database I/O (disposing the service provider that owns the database contexts), which this
    // code performs only through asynchronous APIs; a synchronous Dispose could only block on that I/O.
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
}
