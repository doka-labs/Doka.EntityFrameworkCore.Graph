namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Keeps selected scalar facts aligned with the current charged original edge batch.</summary>
internal interface IGraphFeatureEdgeCursor<TNodeKey, TEdgeKey> : IGraphEdgeCursor<TNodeKey, TEdgeKey>
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Gets the selected facts for exactly the current original batch, or null before a batch.</summary>
    IGraphFeaturePage<TNodeKey>? CurrentFeatures { get; }
}
