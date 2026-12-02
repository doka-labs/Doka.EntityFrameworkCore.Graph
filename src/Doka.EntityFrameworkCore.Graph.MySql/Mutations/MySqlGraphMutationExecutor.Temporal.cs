namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationExecutor : IGraphTemporalMutationExecutor
{
    public GraphSupport InspectTemporalSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        bool node,
        GraphAvailabilityMutationOperation operation,
        string? durationName
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        => MySqlGraphTemporalWriter.Inspect<TGraphKey, TNodeKey, TEdgeKey>(binding, node, durationName);

    public Task<GraphChangeReceipt> ChangeTemporalAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphTemporalMutationRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationBoundaryRunner.RunAsync(
        new MySqlGraphTemporalWriter.Unit<TGraphKey, TNodeKey, TEdgeKey>(
            request,
            cancellationToken),
        cancellationToken);
}
