namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphHostProofServiceRegistration
{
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
