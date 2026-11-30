namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Installs a fixed native proof integration without constructing contexts or granting permission.</summary>
internal interface IGraphHostProofRegistration
{
    /// <summary>Gets the actual EF provider identity this fixed integration supports.</summary>

    // WHY: Each registration passes its own ProviderName to the shared installer; the interface
    // keeps the provider identity part of every registration contract.
    // ReSharper disable once UnusedMemberInSuper.Global
    string ProviderName { get; }

    /// <summary>Installs preserving scoped integration without accessing a context or native state.</summary>
    void ApplyServices(
        IServiceCollection services
    );
}

/// <summary>Exposes actual scoped composition for selected-save topology verification.</summary>
internal interface IGraphHostProofCommandDiagnostics : IRelationalCommandDiagnosticsLogger
{
    /// <summary>Gets the exact privately preserved original native command logger.</summary>
    IRelationalCommandDiagnosticsLogger Original { get; }

    /// <summary>Gets the same lazily resolved rental state as the preparation and execution wrappers.</summary>
    GraphHostProofScopeState State { get; }
}

/// <summary>Preserves the actual final transaction diagnostics aggregate for explicitly lent native markers.</summary>
internal interface IGraphHostProofTransactionDiagnostics : IDiagnosticsLogger<DbLoggerCategory.Database.Transaction>;

/// <summary>Preserves real scoped originals and independently checks the final operational topology.</summary>
internal static class GraphHostProofServiceRegistration
{
    // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
    private static readonly object s_preparerKey = new();

    // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
    private static readonly object s_executorKey = new();

    // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
    private static readonly object s_commandDiagnosticsKey = new();

    // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
    private static readonly object s_transactionDiagnosticsKey = new();

    /// <summary>Applies one closed registration type selected by the immutable provider options.</summary>
    internal static void Install(
        IServiceCollection services,
        Type registrationType
    )
    {
        if (!registrationType.IsClass
            || registrationType.IsAbstract
            || registrationType.ContainsGenericParameters
            || !typeof(IGraphHostProofRegistration).IsAssignableFrom(registrationType))
        {
            throw new ArgumentException(
                "A closed native Host-proof registration is required.",
                nameof(registrationType));
        }

        var registration = (IGraphHostProofRegistration?)Activator.CreateInstance(registrationType)
            ?? throw new InvalidOperationException("The native Host-proof registration could not be constructed.");

        registration.ApplyServices(services);
    }

    /// <summary>Appends the ordinary stateless interceptor only once, preserving all Host instances/order.</summary>
    internal static void ConfigureAdmission(
        DbContextOptionsBuilder options
    )
    {
        var interceptors = options.Options.FindExtension<CoreOptionsExtension>()
            ?.Interceptors;

        if (interceptors?.Any(value =>
            ReferenceEquals(value, GraphHostProofSaveAdmissionInterceptor.Instance)) is not true)
        {
            options.AddInterceptors(GraphHostProofSaveAdmissionInterceptor.Instance);
        }
    }

    /// <summary>Decorates both actual scoped services through one descriptor-preservation authority.</summary>
    internal static void WrapServices(
        IServiceCollection services,
        Type registrationType,
        string providerName
    )
    {
        var previous = services
            .Where(item => !item.IsKeyedService && item.ServiceType == typeof(Topology))
            .ToArray();

        if (previous.Length != 0)
        {
            if (previous.Length != 1
                || previous[0].ImplementationInstance is not Topology topology
                || topology.RegistrationType != registrationType
                || topology.ProviderName != providerName)
            {
                throw TopologyFailure();
            }

            topology.CheckDescriptors(services);

            return;
        }

        // WHY: Validate both originals before changing either service. Provider TryAdd registrations
        // have already run; custom scoped types/factories are preserved instead of guessed native constructors.
        var preparer = FindOriginal<ICommandBatchPreparer>(services);
        var executor = FindOriginal<IBatchExecutor>(services);

        if (services.Any(item => !item.IsKeyedService && item.ServiceType == typeof(GraphHostProofScopeState)))
        {
            throw TopologyFailure();
        }

        var stateDescriptor =
            ServiceDescriptor.Scoped<GraphHostProofScopeState>(provider => new GraphHostProofScopeState(provider));

        var resetDescriptor = ServiceDescriptor.Scoped<IResettableService>(provider =>
            new GraphHostProofPoolReset(provider.GetRequiredService<GraphHostProofScopeState>()));

        services.Add(stateDescriptor);
        services.Add(resetDescriptor);
        var prepared = WrapScoped<ICommandBatchPreparer, GraphHostProofCommandBatchPreparer>(
            services,
            preparer,
            s_preparerKey,
            provider =>
                new GraphHostProofCommandBatchPreparer(provider.GetRequiredService<GraphHostProofScopeState>()));

        var executed = WrapScoped<IBatchExecutor, GraphHostProofBatchExecutor>(
            services,
            executor,
            s_executorKey,
            provider => new GraphHostProofBatchExecutor(provider.GetRequiredService<GraphHostProofScopeState>()));

        services.Add(
            ServiceDescriptor.Singleton(
                new Topology(
                    registrationType,
                    providerName,
                    prepared,
                    executed,
                    stateDescriptor,
                    resetDescriptor)));
    }

    /// <summary>Resolves exactly one real private scoped original without returning its wrapper.</summary>
    internal static T Original<T>(
        IServiceProvider services
    )
        where T : class
    {
        var key = typeof(T) switch
        {
            _ when typeof(T) == typeof(ICommandBatchPreparer) => s_preparerKey,
            _ when typeof(T) == typeof(IBatchExecutor) => s_executorKey,
            _ when typeof(T) == typeof(IRelationalCommandDiagnosticsLogger) => s_commandDiagnosticsKey,
            _ when typeof(T) == typeof(IDiagnosticsLogger<DbLoggerCategory.Database.Transaction>) =>
                s_transactionDiagnosticsKey,
            _ => throw TopologyFailure(),
        };

        var originals = services
            .GetKeyedServices<T>(key)
            .ToArray();

        // WHY: A lazy original factory can resolve the already constructed public wrapper. Never
        // return that wrapper as its own Inner; delegation would recurse instead of reaching native work.
        if (originals.Length != 1
            || originals[0] is null
            || originals[0] is GraphHostProofCommandBatchPreparer
                or GraphHostProofBatchExecutor
                or IGraphHostProofCommandDiagnostics
                or IGraphHostProofTransactionDiagnostics)
        {
            throw TopologyFailure();
        }

        return originals[0];
    }

    /// <summary>Preserves a third real scoped original using the same descriptor and topology authority.</summary>
    internal static void WrapCommandDiagnostics<TWrapper>(
        IServiceCollection services,
        Func<IServiceProvider, TWrapper> create
    )
        where TWrapper : class, IGraphHostProofCommandDiagnostics
    {
        var markers = services
            .Where(item => !item.IsKeyedService && item.ServiceType == typeof(Topology))
            .ToArray();

        if (markers is not [{ ImplementationInstance: Topology topology }])
        {
            throw TopologyFailure();
        }

        topology.InstallCommandDiagnostics(services, create);
    }

    /// <summary>Preserves transaction diagnostics using the same scoped-original descriptor authority.</summary>
    internal static void WrapTransactionDiagnostics<TWrapper>(
        IServiceCollection services,
        Func<IServiceProvider, TWrapper> create
    )
        where TWrapper : class, IGraphHostProofTransactionDiagnostics
    {
        var markers = services
            .Where(item => !item.IsKeyedService && item.ServiceType == typeof(Topology))
            .ToArray();

        if (markers is not [{ ImplementationInstance: Topology topology }])
        {
            throw TopologyFailure();
        }

        topology.InstallTransactionDiagnostics(services, create);
    }

    /// <summary>Checks actual selected provider, scoped instances and late EF replacement intent before SQL.</summary>
    internal static void ValidateFinalTopology(
        DbContext context
    )
    {
        var services = ((IInfrastructure<IServiceProvider>)context).Instance;
        var marker = services
            .GetServices<Topology>()
            .ToArray();

        var options = context.GetService<IDbContextOptions>();
        var selection = options.FindExtension<GraphOptionsExtension>()
            ?.HostProofRegistrationType;

        if (marker.Length != 1
            || selection != marker[0].RegistrationType)
        {
            throw TopologyFailure();
        }

        var topology = marker[0];
        var providers = services
            .GetServices<IDatabaseProvider>()
            .Where(item => item.IsConfigured(options))
            .ToArray();

        if (providers.Length != 1
            || providers[0].Name != topology.ProviderName)
        {
            throw TopologyFailure();
        }

        var originalPreparer = Original<ICommandBatchPreparer>(services);
        var originalExecutor = Original<IBatchExecutor>(services);
        var preparers = services
            .GetServices<ICommandBatchPreparer>()
            .ToArray();

        var executors = services
            .GetServices<IBatchExecutor>()
            .ToArray();

        var state = services.GetRequiredService<GraphHostProofScopeState>();

        if (preparers is not [GraphHostProofCommandBatchPreparer preparer]
            || executors is not [GraphHostProofBatchExecutor executor]
            || !ReferenceEquals(preparer.State, state)
            || !ReferenceEquals(executor.State, state)
            || !ReferenceEquals(preparer.Inner, originalPreparer)
            || !ReferenceEquals(executor.Inner, originalExecutor))
        {
            throw TopologyFailure();
        }

        var replacements = options.FindExtension<CoreOptionsExtension>()
            ?.ReplacedServices;

        var originalCommandDiagnostics = topology.CheckCommandDiagnostics(services, state);
        topology.CheckReplacementIntent(replacements, originalPreparer, originalExecutor, originalCommandDiagnostics);
    }

    private static ServiceDescriptor FindOriginal<T>(
        IServiceCollection services
    )
        where T : class
    {
        ServiceDescriptor? original = null;

        // WHY: Inspect the ordered service descriptors by index and reject conflicting Host service topology.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < services.Count; index++)
        {
            var item = services[index];

            if (item.IsKeyedService
                || item.ServiceType != typeof(T))
            {
                continue;
            }

            if (original is not null
                || item.Lifetime != ServiceLifetime.Scoped
                || item.ImplementationInstance is not null
                || (item.ImplementationType is { } type
                    && (!type.IsClass
                        || type.IsAbstract
                        || type.ContainsGenericParameters
                        || !typeof(T).IsAssignableFrom(type))))
            {
                throw TopologyFailure();
            }

            original = item;
        }

        return original ?? throw TopologyFailure();
    }

    // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
    private static OriginalDescriptors WrapScoped<TService, TWrapper>(
        IServiceCollection services,
        ServiceDescriptor original,
        object key,
        Func<IServiceProvider, TWrapper> create,
        ServiceDescriptor? openGenericSource = null
    )
        where TService : class
        where TWrapper : class, TService
    {
        var keyed = original.ImplementationType is { } type
            ? ServiceDescriptor.DescribeKeyed(typeof(TService), key, type, original.Lifetime)
            : ServiceDescriptor.DescribeKeyed(
                typeof(TService),
                key,
                (provider, _) => (original.ImplementationFactory ?? throw TopologyFailure())(provider),
                original.Lifetime);

        var wrapper = ServiceDescriptor.Scoped<TService>(create);
        if (openGenericSource is null)
        {
            services.Remove(original);
        }

        services.Add(keyed);
        services.Add(wrapper);

        return new OriginalDescriptors(original, keyed, wrapper, openGenericSource);
    }

    private static ServiceDescriptor TransactionDiagnosticsOriginal(
        IServiceCollection services,
        out ServiceDescriptor? openGenericSource
    )
    {
        openGenericSource = null;
        var serviceType = typeof(IDiagnosticsLogger<DbLoggerCategory.Database.Transaction>);

        if (services.Any(item => !item.IsKeyedService && item.ServiceType == serviceType))
        {
            return FindOriginal<IDiagnosticsLogger<DbLoggerCategory.Database.Transaction>>(services);
        }

        var originals = services
            .Where(item => !item.IsKeyedService
                && item.ServiceType == typeof(IDiagnosticsLogger<>))
            .ToArray();

        if (originals is not
            [
                {
                    Lifetime: ServiceLifetime.Scoped,
                    ImplementationType: { IsGenericTypeDefinition: true } implementation,
                },
            ])
        {
            throw TopologyFailure();
        }

        var closed = implementation.MakeGenericType(typeof(DbLoggerCategory.Database.Transaction));

        if (!serviceType.IsAssignableFrom(closed))
        {
            throw TopologyFailure();
        }

        // WHY: EF registers this actual scoped logger as an open generic. Specializing only
        // Transaction preserves its real implementation and every other category's descriptor.
        openGenericSource = originals[0];

        return ServiceDescriptor.Describe(serviceType, closed, openGenericSource.Lifetime);
    }

    private static InvalidOperationException TopologyFailure() => new(
        "The selected Host-proof integration requires its exact scoped wrappers and private native originals.");

    private sealed record OriginalDescriptors(
        ServiceDescriptor Original,
        ServiceDescriptor Keyed,
        ServiceDescriptor Wrapper,
        ServiceDescriptor? OpenGenericSource = null
    );

    /// <summary>Contains installation facts only; it is not a native frame, baseline or save permit.</summary>
    private sealed class Topology
    {
        private readonly OriginalDescriptors _executor;
        private readonly OriginalDescriptors _preparer;
        private readonly ServiceDescriptor _reset;
        private readonly ServiceDescriptor _state;

        private (OriginalDescriptors Descriptors, Type Type)? _commandDiagnostics;
        private (OriginalDescriptors Descriptors, Type Type)? _transactionDiagnostics;

        public Topology(
            Type registrationType,
            string providerName,
            OriginalDescriptors preparer,
            OriginalDescriptors executor,
            ServiceDescriptor state,
            ServiceDescriptor reset
        )
        {
            RegistrationType = registrationType;
            ProviderName = providerName;
            _preparer = preparer;
            _executor = executor;
            _state = state;
            _reset = reset;
        }

        internal Type RegistrationType { get; }

        internal string ProviderName { get; }

        internal void CheckDescriptors(
            IServiceCollection services
        )
        {
            Check(_preparer);
            Check(_executor);

            if (_commandDiagnostics is { } interceptors)
            {
                Check(interceptors.Descriptors);
            }

            if (_transactionDiagnostics is { } transactions)
            {
                Check(transactions.Descriptors);
            }

            if (services.All(item => !ReferenceEquals(item, _state))
                || services.All(item => !ReferenceEquals(item, _reset)))
            {
                throw TopologyFailure();
            }

            void Check(
                OriginalDescriptors pair
            )
            {
                if (services.Count(item => !item.IsKeyedService && item.ServiceType == pair.Original.ServiceType) != 1
                    || services.Count(item => item.IsKeyedService
                        && item.ServiceType == pair.Keyed.ServiceType
                        && ReferenceEquals(item.ServiceKey, pair.Keyed.ServiceKey))
                    != 1
                    || services.All(item => !ReferenceEquals(item, pair.Keyed))
                    || services.All(item => !ReferenceEquals(item, pair.Wrapper)))
                {
                    throw TopologyFailure();
                }

                if (pair.OpenGenericSource is { } source
                    && (services.All(item => !ReferenceEquals(item, source))
                        || services.Count(item => !item.IsKeyedService
                            && item.ServiceType == source.ServiceType)
                        != 1))
                {
                    throw TopologyFailure();
                }
            }
        }

        internal void InstallCommandDiagnostics<TWrapper>(
            IServiceCollection services,
            Func<IServiceProvider, TWrapper> create
        )
            where TWrapper : class, IGraphHostProofCommandDiagnostics
        {
            if (_commandDiagnostics is { } installed)
            {
                if (installed.Type != typeof(TWrapper))
                {
                    throw TopologyFailure();
                }

                CheckDescriptors(services);

                return;
            }

            var original = FindOriginal<IRelationalCommandDiagnosticsLogger>(services);
            var wrapped = WrapScoped<IRelationalCommandDiagnosticsLogger, TWrapper>(
                services,
                original,
                s_commandDiagnosticsKey,
                create);

            _commandDiagnostics = (wrapped, typeof(TWrapper));
        }

        internal void InstallTransactionDiagnostics<TWrapper>(
            IServiceCollection services,
            Func<IServiceProvider, TWrapper> create
        )
            where TWrapper : class, IGraphHostProofTransactionDiagnostics
        {
            if (_transactionDiagnostics is { } installed)
            {
                if (installed.Type != typeof(TWrapper))
                {
                    throw TopologyFailure();
                }

                CheckDescriptors(services);

                return;
            }

            var original = TransactionDiagnosticsOriginal(services, out var openGenericSource);
            var wrapped = WrapScoped<IDiagnosticsLogger<DbLoggerCategory.Database.Transaction>, TWrapper>(
                services,
                original,
                s_transactionDiagnosticsKey,
                create,
                openGenericSource);

            _transactionDiagnostics = (wrapped, typeof(TWrapper));
        }

        internal IRelationalCommandDiagnosticsLogger? CheckCommandDiagnostics(
            IServiceProvider services,
            GraphHostProofScopeState scope
        )
        {
            if (_commandDiagnostics is not { } installed)
            {
                return null;
            }

            var original = Original<IRelationalCommandDiagnosticsLogger>(services);
            var wrappers = services
                .GetServices<IRelationalCommandDiagnosticsLogger>()
                .ToArray();

            if (wrappers is not [IGraphHostProofCommandDiagnostics wrapper]
                || wrapper.GetType() != installed.Type
                || !ReferenceEquals(wrapper.State, scope)
                || !ReferenceEquals(wrapper.Original, original))
            {
                throw TopologyFailure();
            }

            return original;
        }

        // WHY: The EF Core or BCL member this mirrors declares object in its signature.
        internal void CheckReplacementIntent(
            IReadOnlyDictionary<(Type, Type?), Type>? replacements,
            ICommandBatchPreparer originalPreparer,
            IBatchExecutor originalExecutor,
            IRelationalCommandDiagnosticsLogger? originalCommandDiagnostics
        )
        {
            if (replacements is null)
            {
                return;
            }

            Check(_preparer, originalPreparer);
            Check(_executor, originalExecutor);

            if (_commandDiagnostics is { } installed
                && originalCommandDiagnostics is not null)
            {
                Check(installed.Descriptors, originalCommandDiagnostics);
            }

            void Check(
                OriginalDescriptors pair,
                object actual
            )
            {
                if ((replacements.TryGetValue(
                            (pair.Original.ServiceType, pair.Original.ImplementationType),
                            out var type)
                        || replacements.TryGetValue((pair.Original.ServiceType, null), out type))
                    && actual.GetType() != type)
                {
                    throw TopologyFailure();
                }
            }
        }
    }
}
