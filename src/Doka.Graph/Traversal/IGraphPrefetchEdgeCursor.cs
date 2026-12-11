namespace Doka.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Prefetching is off unless PrefetchSourceCount is set,
// and prepared cursors are reused, so most calls complete synchronously. Measured on .NET 10.0.15 (Release, 200,000
// calls): a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending
// call allocates 104 B against 96 B.
/// <summary>Can retain one raw address page before normal demand charges and projects its edge facts.</summary>
internal interface IGraphPrefetchEdgeCursor<TNodeKey, TEdgeKey> : IGraphEdgeCursor<TNodeKey, TEdgeKey>
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Gets raw-address backing slots, excluding native provider buffers.</summary>
    int PreparedCapacity { get; }

    /// <summary>Closes its native reader before returning; no transition or feature is examined.</summary>
    ValueTask PrepareAsync(
        CancellationToken cancellationToken
    );
}
