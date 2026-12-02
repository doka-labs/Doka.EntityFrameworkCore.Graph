namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports removal or absence of the requested logical edge without implying host commit.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The structural or independent logical edge-key type.</typeparam>
[PublicAPI]
public sealed class GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphEdgeRemoveReceipt(
        GraphRemoveOutcome outcome,
        TEdgeKey key
    )
    {
        if (outcome is not (GraphRemoveOutcome.Removed or GraphRemoveOutcome.AlreadyAbsent))
        {
            throw new ArgumentOutOfRangeException(nameof(outcome));
        }

        ArgumentNullException.ThrowIfNull(key);
        Outcome = outcome;
        Key = key;
    }

    /// <summary>Gets the ordinary logical removal outcome.</summary>
    public GraphRemoveOutcome Outcome { get; }

    /// <summary>Gets the requested complete logical key, including an already absent edge.</summary>
    public TEdgeKey Key { get; }
}
