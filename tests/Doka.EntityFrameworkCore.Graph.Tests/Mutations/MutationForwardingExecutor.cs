namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Captures typed forwarding, without existence, creation, conflict or rollback semantics.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class MutationForwardingExecutor : GraphMutationExecutor
{
    /// <summary>Creates the actual scoped forwarding service used by the offline EF fixture.</summary>
    public MutationForwardingExecutor() { }

    internal override System.Data.IsolationLevel RequiredIsolation => System.Data.IsolationLevel.RepeatableRead;

    internal override string ProviderName => NativeProviderName;
    internal string NativeProviderName { get; set; } = "Doka.EntityFrameworkCore.MySql";
    internal int Calls { get; private set; }
    internal int QualificationCalls { get; private set; }
    internal object? LastRequest { get; private set; }
    internal CancellationToken LastToken { get; private set; }
    internal Exception? Failure { get; set; }
    internal GraphSupport Support { get; set; } = GraphSupport.Supported;

    protected override GraphSupport QualifyCore<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding
    )
    {
        QualificationCalls++;

        return Support;
    }

    protected override Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteAddCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        )
    {
        Capture(request, cancellationToken);

        return Failure is { } failure
            ? Task.FromException<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>(failure)
            : Task.FromResult(Receipt(request));
    }

    protected override Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteAddCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeDataAddRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
            CancellationToken cancellationToken
        )
    {
        Capture(request, cancellationToken);

        return Failure is { } failure
            ? Task.FromException<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>(failure)
            : Task.FromResult(Receipt(request.Operation));
    }

    protected override Task<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteRemoveCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        )
    {
        Capture(request, cancellationToken);

        return Failure is { } failure
            ? Task.FromException<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>>(failure)
            : Task.FromResult(
                new GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>(
                    GraphRemoveOutcome.AlreadyAbsent,
                    request.Key));
    }

    protected override Task<GraphChangeReceipt> ExecuteDataChangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
        GraphEdgeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
        CancellationToken cancellationToken
    ) => throw new InvalidOperationException("This fixture does not execute extended mutations.");

    protected override Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteCreateCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("This fixture does not execute extended mutations.");

    protected override Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteCreateCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            GraphData<TData> mapping,
            TData values,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("This fixture does not execute extended mutations.");

    protected override Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteExchangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("This fixture does not execute extended mutations.");

    protected override Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteExchangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            GraphData<TData> mapping,
            TData values,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("This fixture does not execute extended mutations.");

    protected override GraphSupport InspectBulkCore<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        bool references
    ) => throw new InvalidOperationException("This fixture does not execute extended mutations.");

    protected override Task<GraphAddBatchReceipt>
        ExecuteBulkCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
            GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
            Func<GraphEffectSet<GraphCreatedEdge<TGraphKey, TNodeKey, TEdgeKey, TCorrelation>>,
                CancellationToken, Task>? consume,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("This fixture does not execute extended mutations.");

    internal override Task<GraphRemoveBatchReceipt> ExecuteSelectionAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphEdgeSelection<TGraphKey, TNodeKey, TEdgeKey> selection,
        CancellationToken cancellationToken
    ) => throw new InvalidOperationException("This fixture does not execute extended mutations.");

    private void Capture(
        object request,
        CancellationToken cancellationToken
    )
    {
        Calls++;
        LastRequest = request;
        LastToken = cancellationToken;
    }

    private static GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey> Receipt<TGraphKey, TNodeKey, TEdgeKey>(
        GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => new(
        GraphAddOutcome.AlreadyPresent,
        new EdgeReference<TGraphKey, TNodeKey, TEdgeKey>(
            request.Binding.Graph,
            request.Key,
            request.Structure.Source,
            request.Structure.Target,
            request.Binding.ResolveKind(request.Structure)));
}
