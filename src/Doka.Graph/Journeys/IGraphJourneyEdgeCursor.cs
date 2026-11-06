namespace Doka.Graph;

/// <summary>Produces bounded temporal projections for one expansion, with native readers already closed.</summary>
internal interface IGraphJourneyEdgeCursor<TNodeKey, TEdgeKey> : IAsyncDisposable
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Returns null only after true adjacency EOF; static preloading acquires no transition credit.</summary>
    /// <remarks>
    /// A charged arc is a single actual state/edge/direction attempt, not reusable cached edge metadata.
    /// Consumers must not replay that credit for another temporal state or independently analyzed endpoint.
    /// </remarks>
    ValueTask<GraphJourneyEdgeBatch<TNodeKey, TEdgeKey>?> ReadAsync(
        CancellationToken cancellationToken
    );
}
