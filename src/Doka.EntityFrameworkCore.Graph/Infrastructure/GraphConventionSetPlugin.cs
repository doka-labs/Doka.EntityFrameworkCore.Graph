namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Adds graph schema qualification and descriptor capture to the provider's convention pipeline.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class GraphConventionSetPlugin : IConventionSetPlugin
{
    private readonly IReadOnlyList<IGraphProviderModelPolicy> _policies;
    private readonly IGraphProviderModelPolicy _policy;
    private readonly ITypeMappingSource _typeMappings;

    /// <summary>Selects the policy from this context's actual options within its EF service scope.</summary>
    public GraphConventionSetPlugin(
        IEnumerable<IGraphProviderModelPolicy> policies,
        IDatabaseProvider databaseProvider,
        IDbContextOptions options,
        ITypeMappingSource typeMappings
    )
    {
        var extension = options.FindExtension<GraphOptionsExtension>()
            ?? throw new InvalidOperationException("Graph convention services require matching UseGraphs() options.");

        _policy = extension.ResolvePolicy(policies, databaseProvider, options);
        _policies = [_policy];
        _typeMappings = typeMappings;
    }

    /// <inheritdoc />
    public ConventionSet ModifyConventions(
        ConventionSet conventionSet
    )
    {
        ArgumentNullException.ThrowIfNull(conventionSet);
        var runtimeIndex = conventionSet.ModelFinalizedConventions
            .FindIndex(convention => convention is RuntimeModelConvention);

        // WHY: An existing graph bridge does not prove that a caller retained native runtime conversion.
        if (runtimeIndex < 0)
        {
            throw new InvalidOperationException(
                "Graph model binding requires the native EF runtime-model convention.");
        }

        if (!conventionSet
            .ModelFinalizingConventions
            .OfType<GraphModelFinalizingConvention>()
            .Any())
        {
            // WHY: New graph schema must enter native index budgeting before final native facts are captured.
            _policy.AddFinalizingConvention(
                conventionSet,
                new GraphModelFinalizingConvention(_policies, _typeMappings));
        }

        if (!conventionSet
            .ModelFinalizingConventions
            .OfType<GraphModelCaptureConvention>()
            .Any())
        {
            conventionSet.ModelFinalizingConventions.Add(new GraphModelCaptureConvention(_policies, _typeMappings));
        }

        if (!conventionSet
            .ModelFinalizedConventions
            .OfType<GraphModelRuntimeBindingConvention>()
            .Any())
        {
            // WHY: Runtime annotations require the read-only source model. Install the transient binding now,
            // before the native convention copies it, then let graph publication remove it from both models.
            conventionSet.ModelFinalizedConventions.Insert(runtimeIndex, new GraphModelRuntimeBindingConvention());
        }

        if (!conventionSet
            .ModelFinalizedConventions
            .OfType<GraphModelFinalizedConvention>()
            .Any())
        {
            conventionSet.ModelFinalizedConventions.Add(new GraphModelFinalizedConvention());
        }

        return conventionSet;
    }
}
