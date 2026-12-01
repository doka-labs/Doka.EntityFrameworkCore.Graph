namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports one atomic relationship replacement and its actual before and after identities.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete edge key.</typeparam>
/// <param name="Outcome">Whether the relationship changed.</param>
/// <param name="ReplacementOutcome">Whether the replacement original was inserted.</param>
/// <param name="Previous">The actual addressed predecessor.</param>
/// <param name="Current">The actual replacement.</param>
[PublicAPI]
public sealed record GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>(
    GraphChangeOutcome Outcome,
    GraphAddOutcome ReplacementOutcome,
    EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Previous,
    EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Current
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;
