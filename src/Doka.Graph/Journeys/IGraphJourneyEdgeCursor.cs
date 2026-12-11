namespace Doka.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations answer from buffered pages or an
// initialized session and complete synchronously on most calls. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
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
