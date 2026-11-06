namespace Doka.Graph;

/// <summary>Produces bounded owned projection batches without exposing a live native reader to consumers.</summary>
internal interface IGraphEdgeCursor<TNodeKey, TEdgeKey> : IAsyncDisposable
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Reads the next owned batch, or returns null at EOF without allocating an EOF batch.</summary>
    /// <remarks>
    /// Close the native reader before returning a batch. Reserve projection records before materializing
    /// them. If admission evaluation already examines an edge transition, charge that work here and mark
    /// its projection accordingly; static preloading alone is not a transition examination.
    /// </remarks>
    ValueTask<GraphEdgeBatch<TNodeKey, TEdgeKey>?> ReadAsync(
        CancellationToken cancellationToken
    );
}
