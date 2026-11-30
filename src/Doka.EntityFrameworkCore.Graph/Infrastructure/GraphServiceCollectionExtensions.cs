namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Composes graph services with the native provider's existing EF registrations.</summary>
internal static class GraphServiceCollectionExtensions
{
    /// <summary>Registers scoped enumerable plugins without replacing native conventions or code generators.</summary>
    internal static void AddGraphServices(
        IServiceCollection services,
        Type providerPolicyType,
        Type? queryExecutorType = null,
        Type? nativeConventionType = null,
        Type? referenceProviderType = null,
        Type? mutationExecutorType = null,
        Type? hostProofRegistrationType = null
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        RequireScopedRegistration(services, typeof(IConventionSetPlugin), typeof(GraphConventionSetPlugin));
        RequireScopedRegistration(services, typeof(IGraphProviderModelPolicy), providerPolicyType);

        if (nativeConventionType is not null)
        {
            RequireScopedRegistration(services, typeof(IConventionSetPlugin), nativeConventionType);
        }

        // WHY: EF convention plugins are scoped, multi-registration services; native provider plugins must remain.
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IConventionSetPlugin, GraphConventionSetPlugin>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IGraphProviderModelPolicy), providerPolicyType));

        if (nativeConventionType is not null)
        {
            services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IConventionSetPlugin), nativeConventionType));
        }

        if (queryExecutorType is not null)
        {
            RegisterQueryExecutor(services, queryExecutorType);
        }

        if (referenceProviderType is not null)
        {
            RegisterReferenceProvider(services, referenceProviderType);
        }

        if (mutationExecutorType is not null)
        {
            RegisterMutationExecutor(services, mutationExecutorType);
        }

        if (hostProofRegistrationType is not null)
        {
            GraphHostProofServiceRegistration.Install(services, hostProofRegistrationType);
        }
    }

    /// <summary>Requires one exact scoped implementation without duplicates or opaque construction.</summary>
    private static void RegisterMutationExecutor(
        IServiceCollection services,
        Type implementationType
    ) => RegisterExact(
        services,
        ServiceDescriptor.Scoped(typeof(GraphMutationExecutor), implementationType),
        "Graph mutations require one matching scoped executor type.");

    /// <summary>Requires one stateless singleton type without hidden factories or duplicate services.</summary>
    private static void RegisterReferenceProvider(
        IServiceCollection services,
        Type implementationType
    ) => RegisterExact(
        services,
        ServiceDescriptor.Singleton(typeof(GraphReferenceProvider), implementationType),
        "Graph references require one matching singleton provider type.");

    /// <summary>Preserves one exact unkeyed descriptor after validating the shared registration rule.</summary>
    private static void RegisterExact(
        IServiceCollection services,
        ServiceDescriptor expected,
        string message
    )
    {
        var found = false;

        // WHY: Inspect descriptors before TryAdd so conflicting lifetimes and duplicate registrations stay visible.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < services.Count; index++)
        {
            var descriptor = services[index];

            if (descriptor.IsKeyedService
                || descriptor.ServiceType != expected.ServiceType)
            {
                continue;
            }

            if (found
                || descriptor.Lifetime != expected.Lifetime
                || descriptor.ImplementationType != expected.ImplementationType)
            {
                throw new InvalidOperationException(message);
            }

            found = true;
        }

        services.TryAdd(expected);
    }

    /// <summary>
    /// Preserves one matching scoped execution service instead of silently retaining a conflicting one.
    /// </summary>
    private static void RegisterQueryExecutor(
        IServiceCollection services,
        Type implementationType
    )
    {
        // WHY: Inspect the ordered service descriptors by index before TryAdd can retain a conflicting registration.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < services.Count; index++)
        {
            var descriptor = services[index];

            if (!descriptor.IsKeyedService
                && descriptor.ServiceType == typeof(GraphQueryExecutor)
                && (descriptor.Lifetime != ServiceLifetime.Scoped
                    || descriptor.ImplementationType != implementationType))
            {
                throw new InvalidOperationException("Graph query execution requires the matching scoped provider.");
            }
        }

        // WHY: Execution is a separate terminal-resolved service, not another responsibility of the model policy.
        services.TryAddScoped(typeof(GraphQueryExecutor), implementationType);
    }

    /// <summary>Rejects a conflicting lifetime that TryAddEnumerable would otherwise silently retain.</summary>
    private static void RequireScopedRegistration(
        IServiceCollection services,
        Type serviceType,
        Type implementationType
    )
    {
        // WHY: This read-only pass uses IServiceCollection's existing ordered index access.
        // WHY: Inspect service descriptors by index and reject the first conflicting scoped registration.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < services.Count; index++)
        {
            var descriptor = services[index];

            if (!descriptor.IsKeyedService
                && descriptor.ServiceType == serviceType
                && (descriptor.ImplementationType == implementationType
                    || descriptor.ImplementationInstance?.GetType() == implementationType)
                && descriptor.Lifetime != ServiceLifetime.Scoped)
            {
                throw new InvalidOperationException("Graph convention and provider policy services must be scoped.");
            }
        }
    }
}
