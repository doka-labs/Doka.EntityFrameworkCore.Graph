namespace Doka.Graph;

/// <summary>Pairs a complete graph-node address with its captured index sort key.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete node key type.</typeparam>
/// <typeparam name="TSortKey">The qualified scalar or composite sort key type.</typeparam>
/// <remarks>Referenced key objects must retain stable value semantics while indexed.</remarks>
[PublicAPI]
public readonly struct GraphOrderedEntry<TGraphKey, TNodeKey, TSortKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    /// <summary>Creates an entry without changing its node's graph identity.</summary>
    /// <param name="reference">The complete node address.</param>
    /// <param name="sortKey">The captured sort key, including explicitly qualified null values.</param>
    public GraphOrderedEntry(
        NodeReference<TGraphKey, TNodeKey> reference,
        TSortKey sortKey
    )
    {
        reference.EnsureValid();
        Reference = reference;
        SortKey = sortKey;
    }

    /// <summary>Gets the complete graph-node address.</summary>
    public NodeReference<TGraphKey, TNodeKey> Reference { get; }

    /// <summary>Gets the captured qualified sort key.</summary>
    public TSortKey SortKey { get; }

    /// <summary>Creates an internal key fence that is never returned as a successful result.</summary>
    internal GraphOrderedEntry(
        TSortKey sortKey
    )
    {
        Reference = default;
        SortKey = sortKey;
    }
}
