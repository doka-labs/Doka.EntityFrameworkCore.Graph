namespace Doka.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Prefetching is off unless PrefetchSourceCount is set,
// and prepared cursors are reused, so most calls complete synchronously. Measured on .NET 10.0.15 (Release, 200,000
// calls): a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending
// call allocates 104 B against 96 B.
/// <summary>Loads bounded raw source addresses without examining or validating their eventual edge facts.</summary>
internal interface IGraphEdgePrefetchSource<in TNodeKey>
    where TNodeKey : notnull
{
    /// <summary>Gets whether this request selected actual early-source reading.</summary>
    bool IsPrefetchEnabled { get; }

    /// <summary>Prepares only future frontier sources in their existing operation and native read view.</summary>
    ValueTask PrefetchEdgesAsync(
        IEnumerable<TNodeKey> nodes,
        GraphTraversalDirection direction,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    );
}
