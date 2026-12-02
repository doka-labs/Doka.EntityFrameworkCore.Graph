namespace Doka.Graph;

/// <summary>Reads bounded weighted projections without returning an open native reader.</summary>
internal interface IGraphCostEdgeCursor<TNodeKey, TEdgeKey, TCost> : IAsyncDisposable
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct
{
    /// <summary>Returns a nonempty owned batch, or null EOF without allocating an end batch.</summary>
    ValueTask<GraphCostEdgeBatch<TNodeKey, TEdgeKey, TCost>?> ReadAsync(
        CancellationToken cancellationToken
    );
}
