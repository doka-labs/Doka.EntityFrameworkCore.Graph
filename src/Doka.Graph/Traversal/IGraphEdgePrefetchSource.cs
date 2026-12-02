namespace Doka.Graph;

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
