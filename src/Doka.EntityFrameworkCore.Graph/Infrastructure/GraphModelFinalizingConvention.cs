namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reconciles graph schema before the native provider budgets its keys and indexes.</summary>
internal sealed class GraphModelFinalizingConvention : IModelFinalizingConvention
{
    private readonly IReadOnlyList<IGraphProviderModelPolicy> _policies;
    private readonly ITypeMappingSource _typeMappingSource;

    internal GraphModelFinalizingConvention(
        IEnumerable<IGraphProviderModelPolicy> policies,
        ITypeMappingSource typeMappingSource
    )
    {
        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        _policies = Array.AsReadOnly(policies.ToArray());
        _typeMappingSource = typeMappingSource;
    }

    public void ProcessModelFinalizing(
        IConventionModelBuilder modelBuilder,
        IConventionContext<IConventionModelBuilder> context
    ) => GraphModelCompiler.Reconcile(modelBuilder.Metadata, _policies, _typeMappingSource);
}
