namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Applies one immutable provider selection through the native builder's shared EF seam.</summary>
internal static class GraphProviderRegistration
{
    /// <summary>Preserves earlier budgets and rejects a conflicting native owner before publishing options.</summary>
    internal static void Register(
        DbContextOptionsBuilder core,
        Type policyType,
        Type queryExecutorType,
        Type nativeConventionType,
        Type referenceProviderType,
        Type mutationExecutorType,
        Type hostProofRegistrationType,
        Action<GraphOptionsBuilder>? configure
    )
    {
        ArgumentNullException.ThrowIfNull(core);
        var previous = core.Options.FindExtension<GraphOptionsExtension>();

        if (previous is not null
            && (previous.ProviderPolicyType != policyType
                || (previous.QueryExecutorType is { } query && query != queryExecutorType)
                || (previous.NativeConventionType is { } convention && convention != nativeConventionType)
                || (previous.ReferenceProviderType is { } reference && reference != referenceProviderType)
                || (previous.MutationExecutorType is { } mutation && mutation != mutationExecutorType)
                || (previous.HostProofRegistrationType is { } proof && proof != hostProofRegistrationType)))
        {
            throw new InvalidOperationException("Only one graph provider policy can be selected per context.");
        }

        var extension = previous is not null
            && previous.QueryExecutorType == queryExecutorType
            && previous.NativeConventionType == nativeConventionType
            && previous.ReferenceProviderType == referenceProviderType
            && previous.MutationExecutorType == mutationExecutorType
            && previous.HostProofRegistrationType == hostProofRegistrationType
                ? previous
                : new GraphOptionsExtension(
                    policyType,
                    previous?.QueryDefaults,
                    previous?.QueryLimits,
                    queryExecutorType,
                    nativeConventionType,
                    referenceProviderType,
                    mutationExecutorType,
                    hostProofRegistrationType);

        if (configure is not null)
        {
            var builder = new GraphOptionsBuilder(extension);
            configure(builder);
            extension = builder.Build();
        }

        if (!ReferenceEquals(previous, extension))
        {
            ((IDbContextOptionsBuilderInfrastructure)core).AddOrUpdateExtension(extension);
        }

        // WHY: Admission is ordinary EF options state and must survive late service replacement.
        // Publish it only after the Host callback succeeds, preserving atomic configuration overlays.
        GraphHostProofServiceRegistration.ConfigureAdmission(core);
    }
}
