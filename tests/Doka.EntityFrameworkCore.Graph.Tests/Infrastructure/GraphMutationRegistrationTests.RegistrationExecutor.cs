namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationRegistrationTests
{
    /// <summary>Keeps registration-only probes incapable of producing a successful native receipt.</summary>
    private abstract class RegistrationExecutor : GraphMutationExecutor
    {
        internal override System.Data.IsolationLevel RequiredIsolation => System.Data.IsolationLevel.RepeatableRead;

        internal override string ProviderName => "Doka.EntityFrameworkCore.MySql";

        protected override Task<GraphChangeReceipt> ExecuteDataChangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("A registration probe cannot execute extended graph mutations.");

        protected override Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>
            ExecuteCreateCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
                GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
                CancellationToken cancellationToken
            ) => throw new InvalidOperationException("A registration probe cannot execute extended graph mutations.");

        protected override Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>
            ExecuteCreateCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
                GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
                GraphData<TData> mapping,
                TData values,
                CancellationToken cancellationToken
            ) => throw new InvalidOperationException("A registration probe cannot execute extended graph mutations.");

        protected override Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>>
            ExecuteExchangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
                GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
                CancellationToken cancellationToken
            ) => throw new InvalidOperationException("A registration probe cannot execute extended graph mutations.");

        protected override Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>>
            ExecuteExchangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
                GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
                GraphData<TData> mapping,
                TData values,
                CancellationToken cancellationToken
            ) => throw new InvalidOperationException("A registration probe cannot execute extended graph mutations.");

        protected override GraphSupport InspectBulkCore<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
            GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
            bool references
        ) => throw new InvalidOperationException("A registration probe cannot execute extended graph mutations.");

        protected override Task<GraphAddBatchReceipt>
            ExecuteBulkCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
                GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
                Func<GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>,
                    CancellationToken, Task>? consume,
                CancellationToken cancellationToken
            ) => throw new InvalidOperationException("A registration probe cannot execute extended graph mutations.");

        internal override Task<GraphRemoveBatchReceipt> ExecuteSelectionAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeSelection<TGraphKey, TNodeKey, TEdgeKey> selection,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("A registration probe cannot execute extended graph mutations.");

        protected override GraphSupport QualifyCore<TGraphKey, TNodeKey, TEdgeKey>(
            GraphMutationBinding<TGraphKey> binding
        ) => throw new InvalidOperationException("A registration probe cannot qualify productive mutations.");

        protected override Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>
            ExecuteAddCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
                GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
                CancellationToken cancellationToken
            ) => throw new InvalidOperationException("A registration probe cannot write original edges.");

        protected override Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>
            ExecuteAddCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
                GraphEdgeDataAddRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
                CancellationToken cancellationToken
            ) => throw new InvalidOperationException("A registration probe cannot write original edge data.");

        protected override Task<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>>
            ExecuteRemoveCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
                GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
                CancellationToken cancellationToken
            ) => throw new InvalidOperationException("A registration probe cannot remove original edges.");
    }
}
