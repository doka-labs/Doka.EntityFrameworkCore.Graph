namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Stores immutable graph registration and context-local host budget settings.</summary>
internal sealed class GraphOptionsExtension : IDbContextOptionsExtension
{
    internal GraphOptionsExtension(
        Type providerPolicyType,
        GraphQueryOptions? queryDefaults = null,
        GraphQueryOptions? queryLimits = null,
        Type? queryExecutorType = null,
        Type? nativeConventionType = null,
        Type? referenceProviderType = null,
        Type? mutationExecutorType = null,
        Type? hostProofRegistrationType = null
    )
    {
        ArgumentNullException.ThrowIfNull(providerPolicyType);

        if (!providerPolicyType.IsClass
            || providerPolicyType.IsAbstract
            || !typeof(IGraphProviderModelPolicy).IsAssignableFrom(providerPolicyType))
        {
            throw new ArgumentException(
                "A concrete graph provider model policy is required.",
                nameof(providerPolicyType));
        }

        if (queryExecutorType is not null
            && (!queryExecutorType.IsClass
                || queryExecutorType.IsAbstract
                || !typeof(GraphQueryExecutor).IsAssignableFrom(queryExecutorType)))
        {
            throw new ArgumentException("A concrete graph query executor is required.", nameof(queryExecutorType));
        }

        if (nativeConventionType is not null
            && (!nativeConventionType.IsClass
                || nativeConventionType.IsAbstract
                || !typeof(IConventionSetPlugin).IsAssignableFrom(nativeConventionType)))
        {
            throw new ArgumentException(
                "A concrete graph native convention plugin is required.",
                nameof(nativeConventionType));
        }

        if (referenceProviderType is not null
            && (!referenceProviderType.IsClass
                || referenceProviderType.IsAbstract
                || referenceProviderType.ContainsGenericParameters
                || !typeof(GraphReferenceProvider).IsAssignableFrom(referenceProviderType)))
        {
            throw new ArgumentException(
                "A concrete graph reference provider is required.",
                nameof(referenceProviderType));
        }

        if (mutationExecutorType is not null
            && (!mutationExecutorType.IsClass
                || mutationExecutorType.IsAbstract
                || mutationExecutorType.ContainsGenericParameters
                || !typeof(GraphMutationExecutor).IsAssignableFrom(mutationExecutorType)))
        {
            throw new ArgumentException(
                "A closed concrete graph mutation executor is required.",
                nameof(mutationExecutorType));
        }

        if (hostProofRegistrationType is not null
            && (!hostProofRegistrationType.IsClass
                || hostProofRegistrationType.IsAbstract
                || hostProofRegistrationType.ContainsGenericParameters
                || !typeof(IGraphHostProofRegistration).IsAssignableFrom(hostProofRegistrationType)))
        {
            throw new ArgumentException(
                "A closed concrete graph Host-proof registration is required.",
                nameof(hostProofRegistrationType));
        }

        ProviderPolicyType = providerPolicyType;
        QueryExecutorType = queryExecutorType;
        NativeConventionType = nativeConventionType;
        ReferenceProviderType = referenceProviderType;
        MutationExecutorType = mutationExecutorType;
        HostProofRegistrationType = hostProofRegistrationType;
        QueryDefaults = queryDefaults;
        QueryLimits = queryLimits;
        Info = new ExtensionInfo(this);
    }

    internal Type ProviderPolicyType { get; }
    internal Type? QueryExecutorType { get; }
    internal Type? NativeConventionType { get; }
    internal Type? ReferenceProviderType { get; }

    /// <summary>Gets the optional exact native mutation implementation selected by this registration.</summary>
    internal Type? MutationExecutorType { get; }

    /// <summary>Gets the optional exact native module that preserves the selected EF save pipeline.</summary>
    internal Type? HostProofRegistrationType { get; }

    internal GraphQueryOptions? QueryDefaults { get; }
    internal GraphQueryOptions? QueryLimits { get; }

    /// <inheritdoc />
    public DbContextOptionsExtensionInfo Info { get; }

    /// <inheritdoc />
    IDbContextOptionsExtension IDbContextOptionsExtension.ApplyDefaults(
        IDbContextOptions options
    ) => this;

    /// <inheritdoc />
    void IDbContextOptionsExtension.ApplyServices(
        IServiceCollection services
    ) => GraphServiceCollectionExtensions.AddGraphServices(
        services,
        ProviderPolicyType,
        QueryExecutorType,
        NativeConventionType,
        ReferenceProviderType,
        MutationExecutorType,
        HostProofRegistrationType);

    /// <inheritdoc />
    void IDbContextOptionsExtension.Validate(
        IDbContextOptions options
    )
    {
        QueryDefaults?.Validate();
        QueryLimits?.Validate();
    }

    /// <summary>Requires the exact selected scoped policy and the actual configured EF provider.</summary>
    internal IGraphProviderModelPolicy ResolvePolicy(
        IEnumerable<IGraphProviderModelPolicy> policies,
        IDatabaseProvider databaseProvider,
        IDbContextOptions options
    )
    {
        IGraphProviderModelPolicy? selected = null;

        foreach (var policy in policies)
        {
            if (policy.GetType() != ProviderPolicyType)
            {
                continue;
            }

            if (selected is not null)
            {
                throw new InvalidOperationException("The selected graph provider policy is registered more than once.");
            }

            selected = policy;
        }

        if (selected is null
            || !databaseProvider.IsConfigured(options)
            || !string.Equals(databaseProvider.Name, selected.ProviderName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "The graph registration does not match the context's actual native database-provider services.");
        }

        return selected;
    }

    /// <summary>Rejects missing, additional or foreign reference services in the actual EF service scope.</summary>
    internal GraphReferenceProvider ResolveReferenceProvider(
        IEnumerable<GraphReferenceProvider> providers,
        string providerName
    )
    {
        GraphReferenceProvider? selected = null;

        foreach (var provider in providers)
        {
            if (selected is not null
                || provider.GetType() != ReferenceProviderType)
            {
                throw new InvalidOperationException("Graph references require exactly one matching native provider.");
            }

            selected = provider;
        }

        if (selected is null
            || !string.Equals(selected.ProviderName, providerName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The graph reference provider does not match the selected provider.");
        }

        return selected;
    }

    /// <summary>Checks actual EF-scope instances without inferring inaccessible descriptor provenance.</summary>
    internal GraphMutationExecutor? ResolveMutationExecutor(
        IEnumerable<GraphMutationExecutor> executors,
        string? providerName
    )
    {
        if (MutationExecutorType is null)
        {
            return null;
        }

        GraphMutationExecutor? selected = null;

        foreach (var executor in executors)
        {
            if (selected is not null
                || executor.GetType() != MutationExecutorType)
            {
                throw new InvalidOperationException(
                    "Graph mutations require exactly one native executor of the selected implementation type.");
            }

            selected = executor;
        }

        if (selected is not null
            && !string.Equals(selected.ProviderName, providerName, StringComparison.Ordinal))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.ProviderMismatch,
                "The mutation executor does not match this graph binding's native provider.");
        }

        return selected;
    }

    /// <summary>Identifies service configuration without capturing the first context's query budgets.</summary>
    private sealed class ExtensionInfo : DbContextOptionsExtensionInfo
    {
        internal ExtensionInfo(
            GraphOptionsExtension extension
        ) : base(extension) { }

        private GraphOptionsExtension GraphExtension => (GraphOptionsExtension)Extension;

        /// <inheritdoc />
        public override bool IsDatabaseProvider => false;

        /// <inheritdoc />
        public override string LogFragment => "using Graphs ";

        /// <inheritdoc />
        public override int GetServiceProviderHashCode() => HashCode.Combine(
            GraphExtension.ProviderPolicyType,
            GraphExtension.QueryExecutorType,
            GraphExtension.NativeConventionType,
            GraphExtension.ReferenceProviderType,
            GraphExtension.MutationExecutorType,
            GraphExtension.HostProofRegistrationType);

        /// <inheritdoc />
        public override void PopulateDebugInfo(
            IDictionary<string, string> debugInfo
        )
        {
            debugInfo["Doka:Graph:ProviderPolicy"] = GraphExtension.ProviderPolicyType.FullName
                ?? GraphExtension.ProviderPolicyType.Name;

            debugInfo["Doka:Graph:QueryExecutor"] = GraphExtension.QueryExecutorType?.FullName ?? "none";
            debugInfo["Doka:Graph:NativeConvention"] = GraphExtension.NativeConventionType?.FullName ?? "none";
            debugInfo["Doka:Graph:ReferenceProvider"] = GraphExtension.ReferenceProviderType?.FullName ?? "none";
            debugInfo["Doka:Graph:MutationExecutor"] = GraphExtension.MutationExecutorType?.FullName ?? "none";
            debugInfo["Doka:Graph:HostProofRegistration"] =
                GraphExtension.HostProofRegistrationType?.FullName ?? "none";
        }

        /// <inheritdoc />
        public override bool ShouldUseSameServiceProvider(
            DbContextOptionsExtensionInfo other
        ) => other is ExtensionInfo info

            // WHY: Budgets belong to current scoped options and do not change shared model or service shape.
            && GraphExtension.ProviderPolicyType == info.GraphExtension.ProviderPolicyType
            && GraphExtension.QueryExecutorType == info.GraphExtension.QueryExecutorType
            && GraphExtension.NativeConventionType == info.GraphExtension.NativeConventionType
            && GraphExtension.ReferenceProviderType == info.GraphExtension.ReferenceProviderType
            && GraphExtension.MutationExecutorType == info.GraphExtension.MutationExecutorType
            && GraphExtension.HostProofRegistrationType == info.GraphExtension.HostProofRegistrationType;
    }
}
