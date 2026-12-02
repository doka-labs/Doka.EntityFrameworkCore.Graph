namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports an actual node addition without implying Host commit or retaining a Host entity.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
[PublicAPI]
public sealed class GraphNodeAddReceipt<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    internal GraphNodeAddReceipt(
        GraphAddOutcome outcome,
        NodeReference<TGraphKey, TNodeKey> node
    )
    {
        node.EnsureValid();
        Outcome = outcome;
        Node = node;
    }

    /// <summary>Gets whether participation was added or already present.</summary>
    public GraphAddOutcome Outcome { get; }

    /// <summary>Gets the complete actual node identity.</summary>
    public NodeReference<TGraphKey, TNodeKey> Node { get; }
}
