namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphMutationExecutor
{
    internal Task<GraphChangeReceipt> ExecuteCostChangeAsync<TGraphKey, TNodeKey, TEdgeKey, TCost>(
        GraphCostChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
    {
        cancellationToken.ThrowIfCancellationRequested();
        request.Operation.Binding.HostBinding.ValidateReferenceAddress();
        request.Operation.Binding.RequireCompatible(request.Operation.ReferenceOperand);
        GraphQueryQualification.EnsureExecutable(
            QualifyCostChange<TGraphKey, TNodeKey, TEdgeKey, TCost>(
                request.Operation.Binding,
                request.Name,
                request.Signed));

        GraphCostConstant.Validate(request.Value, request.Signed);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.EdgeCost,
            ProviderName,
            (Executor: this, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.ExecuteCostChangeCoreAsync(state.Request, operationCancellationToken),
            null,
            cancellationToken);
    }

    internal GraphSupport QualifyCostChange<TGraphKey, TNodeKey, TEdgeKey, TCost>(
        GraphMutationBinding<TGraphKey> binding,
        string name,
        bool signed
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
    {
        var common = GraphQueryQualification.Combine(
            Qualify<TGraphKey, TNodeKey, TEdgeKey>(binding, GraphEdgeMutationOperation.Ensure),
            GraphCostQualificationRules.Inspect(binding.Descriptor, name, typeof(TCost), signed, true));

        return GraphQueryQualification.Combine(common, QualifyCostChangeCore());
    }

    protected virtual GraphSupport QualifyCostChangeCore() => new(
        GraphSupportStatus.Unsupported,
        [new GraphSupportRequirement("NativeCostMutationExecutorRequired")]);

    protected virtual Task<GraphChangeReceipt> ExecuteCostChangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TCost>(
        GraphCostChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        => throw new GraphQueryException(
            GraphQueryFailureReason.UnsupportedCombination,
            "The provider does not implement mapped cost assignment.");
}
