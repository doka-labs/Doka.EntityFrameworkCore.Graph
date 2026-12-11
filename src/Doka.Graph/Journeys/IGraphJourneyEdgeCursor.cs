namespace Doka.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations answer from buffered pages or an
// initialized session and complete synchronously on most calls. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
// WHY: Implementations release owned asynchronous resources, such as readers, sessions, inner cursors or cleanup
// commands, and keep original and cleanup failures in order; a synchronous Dispose on this contract would have to block
// on that work, so the interface offers only DisposeAsync.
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
