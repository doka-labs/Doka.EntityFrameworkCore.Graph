namespace Doka.Graph;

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
