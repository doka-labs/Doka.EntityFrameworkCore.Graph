namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports node withdrawal independently of physical incident arc counts.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
[PublicAPI]
public sealed class GraphNodeRemoveReceipt<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    internal GraphNodeRemoveReceipt(
        GraphRemoveOutcome outcome,
        NodeReference<TGraphKey, TNodeKey> node
    )
    {
        node.EnsureValid();
        Outcome = outcome;
        Node = node;
    }

    /// <summary>Gets whether participation was removed or already absent.</summary>
    public GraphRemoveOutcome Outcome { get; }

    /// <summary>Gets the complete requested node identity.</summary>
    public NodeReference<TGraphKey, TNodeKey> Node { get; }
}
