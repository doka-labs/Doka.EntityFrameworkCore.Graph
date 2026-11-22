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

/// <summary>Reports the number of logical originals removed within one atomic mutation.</summary>
/// <param name="Removed">The actual logical original count, independently of physical orientations.</param>
[PublicAPI]
public sealed record GraphRemoveBatchReceipt(long Removed);

/// <summary>Reports explicit instance end without implying an outer Host commit.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <param name="Graph">The complete ended instance identity.</param>
[PublicAPI]
public sealed record GraphInstanceEndReceipt<TGraphKey>(GraphReference<TGraphKey> Graph)
    where TGraphKey : notnull;
