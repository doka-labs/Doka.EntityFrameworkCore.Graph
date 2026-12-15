namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Composes preserving Host-proof services with the actual native Doka registrations.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class MySqlGraphHostProofRegistration : IGraphHostProofRegistration
{
    private static readonly ServiceDescriptor[] s_observers =
    [
        ServiceDescriptor.Scoped<MySqlGraphHostProofTransactionObserver>(provider
            => new MySqlGraphHostProofTransactionObserver(provider)),
        ServiceDescriptor.Scoped<IResettableService>(provider
            => provider.GetRequiredService<MySqlGraphHostProofTransactionObserver>()),
        ServiceDescriptor.Scoped<MySqlGraphHostProofConnectionObserver>(_
            => new MySqlGraphHostProofConnectionObserver()),
        ServiceDescriptor.Scoped<IInterceptor>(provider
            => provider.GetRequiredService<MySqlGraphHostProofConnectionObserver>()),
        ServiceDescriptor.Singleton<IInterceptor>(new MySqlGraphExactSortInterceptor()),
        ServiceDescriptor.Scoped<GraphHostSaveCoordinator, MySqlGraphHostSaveCoordinator>(),
    ];

    /// <summary>Creates a stateless registration module without a context, model or connection.</summary>
    public MySqlGraphHostProofRegistration() { }

    /// <inheritdoc />
    public string ProviderName => MySqlGraphOperationQualification.ProviderName;

    /// <inheritdoc />
    public void ApplyServices(
        IServiceCollection services
    )
    {
        // WHY: EF extension enumeration need not put the provider first. Its existing TryAdd
        // authority preserves custom originals and NestedSet's IDatabase in either order.
        services.AddEntityFrameworkDokaMySql();
        MySqlGraphPagingServices.Install(services);
        MySqlGraphJournalMigrationsDiffer.Install(services);
        GraphHostProofServiceRegistration.WrapServices(services, GetType(), ProviderName);
        GraphHostProofServiceRegistration.WrapCommandDiagnostics(
            services,
            static provider => new MySqlGraphHostProofCommandDiagnostics(provider));

        GraphHostProofServiceRegistration.WrapTransactionDiagnostics(
            services,
            static provider => new MySqlGraphNativeMarkerDiagnostics(provider));

        // WHY: Descriptor identity makes repeat installation idempotent without constructing scoped
        // observers. The transaction observer's ordinary final bridge supplies its only callbacks.
        foreach (var descriptor in s_observers)
        {
            if (services.All(item => !ReferenceEquals(item, descriptor)))
            {
                services.Add(descriptor);
            }
        }
    }
}
