namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports one logical edge addition without implying host commit or returning host entities.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The structural or independent logical edge-key type.</typeparam>
[PublicAPI]
public sealed class GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphEdgeAddReceipt(
        GraphAddOutcome outcome,
        EdgeReference<TGraphKey, TNodeKey, TEdgeKey> edge
    )
    {
        if (outcome is not (GraphAddOutcome.Added or GraphAddOutcome.AlreadyPresent))
        {
            throw new ArgumentOutOfRangeException(nameof(outcome));
        }

        edge.EnsureValid();

        if (edge.Graph.Domain is null)
        {
            throw new ArgumentException("A receipt requires a complete graph reference.", nameof(edge));
        }

        Outcome = outcome;
        Edge = edge;
    }

    /// <summary>Gets the outcome for the single requested logical edge, independently of physical arc count.</summary>
    public GraphAddOutcome Outcome { get; }

    /// <summary>Gets the qualified logical identity and original orientation without retaining the context.</summary>
    public EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Edge { get; }
}
