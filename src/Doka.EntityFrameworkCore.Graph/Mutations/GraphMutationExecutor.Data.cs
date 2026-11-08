namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphMutationExecutor
{
    internal Task<GraphChangeReceipt> ExecuteDataChangeAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
        GraphEdgeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        cancellationToken.ThrowIfCancellationRequested();
        request.Operation.Binding.HostBinding.ValidateReferenceAddress();
        request.Operation.Binding.RequireCompatible(request.Operation.ReferenceOperand);
        GraphQueryQualification.EnsureExecutable(
            Qualify<TGraphKey, TNodeKey, TEdgeKey>(
                request.Operation.Binding,
                GraphEdgeMutationOperation.Ensure,
                request.Mapping.Name,
                typeof(TData)));

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.EdgeData,
            ProviderName,
            (Executor: this, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.ExecuteDataChangeCoreAsync(state.Request, operationCancellationToken),
            null,
            cancellationToken);
    }

    protected abstract Task<GraphChangeReceipt> ExecuteDataChangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
        GraphEdgeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;
}
