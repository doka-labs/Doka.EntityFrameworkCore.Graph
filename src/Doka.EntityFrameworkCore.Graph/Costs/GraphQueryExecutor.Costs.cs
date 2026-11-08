namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphQueryExecutor
{
    internal GraphSupport QualifyCost<TGraphKey, TNodeKey, TEdgeKey, TCost>(
        GraphCostRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
    {
        var common = GraphQueryQualification.Combine(
            GraphQueryQualification.Inspect(request.Read),
            GraphCostQualificationRules.Inspect(
                request.Read.Binding.Descriptor,
                request.Name,
                typeof(TCost),
                request.Signed));

        return GraphQueryQualification.Combine(common, QualifyCostCore(request));
    }

    internal Task<TResult> ExecuteCostAsync<TGraphKey, TNodeKey, TEdgeKey, TCost, TResult>(
        GraphCostRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
    {
        cancellationToken.ThrowIfCancellationRequested();
        GraphQueryQualification.EnsureExecutable(QualifyCost(request));

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.CostPath,
            ProviderName,
            (Executor: this, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.ExecuteCostCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TCost, TResult>(
                    state.Request,
                    operationCancellationToken),
            static result => result switch
            {
                GraphCostPathExploration<GraphCostPath<TGraphKey, TNodeKey, TEdgeKey, TCost>,
                    GraphCostPathResult<TGraphKey, TNodeKey, TEdgeKey, TCost>> exploration => exploration.StopReason,
                GraphCostPathExploration<GraphCostPath<TGraphKey, TNodeKey, TEdgeKey, TCost>,
                    GraphSignedCostResult<TGraphKey, TNodeKey, TEdgeKey, TCost>> exploration => exploration.StopReason,
                _ => GraphStopReason.Completed,
            },
            cancellationToken);
    }

    protected virtual GraphSupport QualifyCostCore<TGraphKey, TNodeKey, TEdgeKey, TCost>(
        GraphCostRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        => new(GraphSupportStatus.Unsupported, [new GraphSupportRequirement("NativeCostExecutorRequired")]);

    protected virtual Task<TResult> ExecuteCostCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TCost, TResult>(
        GraphCostRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        => throw new GraphQueryException(
            GraphQueryFailureReason.UnsupportedCombination,
            "The provider does not implement the selected exact-cost terminal.");
}
