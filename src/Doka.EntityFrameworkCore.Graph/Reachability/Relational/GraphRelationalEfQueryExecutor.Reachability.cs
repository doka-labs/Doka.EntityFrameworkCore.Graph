namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalEfQueryExecutor
{
    /// <inheritdoc />
    protected override async Task<bool> ReachabilityCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
    {
        if (request.Binding.Options.Algorithms is { BidirectionalPairs: true } or { PrefetchSourceCount: > 0 })
        {
            return await base
                .ReachabilityCoreAsync(request, cancellationToken)
                .ConfigureAwait(false);
        }

        var result = await RunDatabaseReachabilityAsync(request, cancellationToken)
            .ConfigureAwait(false);

        return result.IsReachable ?? throw new InvalidOperationException("An exact reachability query needs proof.");
    }

    /// <inheritdoc />
    protected override Task<GraphReachabilityExploration> ExploreReachabilityCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    ) => RunDatabaseReachabilityAsync(request, cancellationToken);

    private Task<GraphReachabilityExploration> RunDatabaseReachabilityAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var execution = new GraphExecutionScope(
            request.Binding.Options,
            timeProvider: null,
            observations: request.Binding.Options.Algorithms?.StructuralObservations,
            cancellationToken: cancellationToken);

        var source = new GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>(request, ReadPlatform);

        // WHY: Returns the ValueTask of GraphRelationalNodeWorkset.CreateAsync unchanged for the createWorkset contract of
        // GraphRelationalReachability.RunAsync.
        ValueTask<GraphWorkset<TNodeKey>> Create(
            CancellationToken factoryCancellationToken
        ) => GraphRelationalNodeWorkset<TNodeKey>.CreateAsync(
            request.Binding.HostBinding,
            request.Binding.GraphInstance,
            source.GetInitializedSession(execution, factoryCancellationToken),
            ReadPlatform.WorkspaceDialect,
            factoryCancellationToken,
            request.Binding.Options.Algorithms?.DiscoveryRoundWorkset ?? false);

        IGraphEdgeCursor<TNodeKey, TEdgeKey> Open(
            GraphWorkset<TNodeKey> _,
            GraphWorksetPortion<TNodeKey> portion
        ) => new GraphRelationalPortionCursor<TGraphKey, TNodeKey, TEdgeKey>(
            source,
            portion,
            request.Direction,
            execution);

        return RunAsync<TGraphKey, TNodeKey, TEdgeKey, GraphReachabilityExploration>(
            source,
            request,
            (_, operation, callbackCancellationToken) => GraphRelationalReachability.RunAsync(
                operation,
                source,
                execution,
                Create,
                Open,
                callbackCancellationToken),
            cancellationToken);
    }
}
