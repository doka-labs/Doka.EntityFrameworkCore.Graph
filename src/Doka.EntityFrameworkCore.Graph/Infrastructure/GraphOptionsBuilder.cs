namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Configures independently optional graph query defaults and host hard limits.</summary>
/// <remarks>
/// Repeated calls preserve omitted dimensions and overlay only explicit non-null values.
/// Defaults and hard limits remain separate; a call value cannot bypass its host hard limit.
/// </remarks>
[PublicAPI]
public sealed class GraphOptionsBuilder
{
    private readonly Type? _hostProofRegistrationType;
    private readonly Type? _mutationExecutorType;
    private readonly Type? _nativeConventionType;
    private readonly Type _providerPolicyType;
    private readonly Type? _queryExecutorType;
    private readonly Type? _referenceProviderType;
    private GraphQueryOptions? _defaults;
    private GraphQueryOptions? _limits;

    internal GraphOptionsBuilder(
        GraphOptionsExtension extension
    )
    {
        _providerPolicyType = extension.ProviderPolicyType;
        _queryExecutorType = extension.QueryExecutorType;
        _nativeConventionType = extension.NativeConventionType;
        _referenceProviderType = extension.ReferenceProviderType;
        _mutationExecutorType = extension.MutationExecutorType;
        _hostProofRegistrationType = extension.HostProofRegistrationType;
        _defaults = extension.QueryDefaults;
        _limits = extension.QueryLimits;
    }

    /// <summary>Overlays defaults used when an individual query omits the corresponding budget.</summary>
    /// <param name="defaults">Explicit dimensions in the shared graph budget units.</param>
    /// <returns>This configuration builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="defaults" /> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A supplied budget is negative.</exception>
    public GraphOptionsBuilder QueryDefaults(
        GraphQueryOptions defaults
    )
    {
        ArgumentNullException.ThrowIfNull(defaults);
        defaults.Validate();
        _defaults = Overlay(_defaults, defaults);

        return this;
    }

    /// <summary>Overlays hard limits that remain effective for defaults and explicit query values.</summary>
    /// <param name="limits">Explicit ceilings in the shared graph budget units.</param>
    /// <returns>This configuration builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="limits" /> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A supplied budget is negative.</exception>
    public GraphOptionsBuilder QueryLimits(
        GraphQueryOptions limits
    )
    {
        ArgumentNullException.ThrowIfNull(limits);
        limits.Validate();
        _limits = Overlay(_limits, limits);

        return this;
    }

    /// <summary>Publishes an immutable options value only after the entire callback succeeds.</summary>
    internal GraphOptionsExtension Build() => new(
        _providerPolicyType,
        _defaults,
        _limits,
        _queryExecutorType,
        _nativeConventionType,
        _referenceProviderType,
        _mutationExecutorType,
        _hostProofRegistrationType);

    /// <summary>Preserves omitted dimensions without applying defaults or changing hard-limit semantics.</summary>
    private static GraphQueryOptions Overlay(
        GraphQueryOptions? previous,
        GraphQueryOptions next
    ) => new()
    {
        MaxElapsedTime = next.MaxElapsedTime ?? previous?.MaxElapsedTime,
        MaxExaminedTransitions = next.MaxExaminedTransitions ?? previous?.MaxExaminedTransitions,
        MaxRetainedSearchStates = next.MaxRetainedSearchStates ?? previous?.MaxRetainedSearchStates,
    };
}
