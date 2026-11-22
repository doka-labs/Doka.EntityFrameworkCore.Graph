namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes the ordinary result of one logical idempotent edge addition.</summary>
[PublicAPI]
public enum GraphAddOutcome
{
    /// <summary>The requested logical edge was added.</summary>
    Added,

    /// <summary>The qualified logical edge already satisfied the supplied claims.</summary>
    AlreadyPresent,
}

/// <summary>Describes the ordinary result of one logical unconditional edge removal.</summary>
[PublicAPI]
public enum GraphRemoveOutcome
{
    /// <summary>The addressed logical edge was removed.</summary>
    Removed,

    /// <summary>The addressed logical edge was already absent.</summary>
    AlreadyAbsent,
}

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
