namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Transfers one generation-owned flat index node without serializing its typed coordinates.</summary>
/// <typeparam name="TNodeKey">The canonical node key type.</typeparam>
internal sealed class GraphNodeIndexStoredNode<TNodeKey>
    where TNodeKey : notnull
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly object?[] _sortValues;

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Takes ownership of fresh scalar arrays supplied by a qualified builder or reader.</summary>
    internal GraphNodeIndexStoredNode(
        long ordinal,
        TNodeKey key,
        int sourceOrdinal,
        long? left,
        long? right,
        int splitAxis,
        double splitValue,
        double[] coordinates,
        object?[] sortValues,
        long nodeRank = 0,
        long minimumNodeRank = 0
    )
    {
        Ordinal = ordinal;
        NodeRank = nodeRank;
        MinimumNodeRank = minimumNodeRank;
        Key = key;
        SourceOrdinal = sourceOrdinal;
        Left = left;
        Right = right;
        SplitAxis = splitAxis;
        SplitValue = splitValue;
        Coordinates = coordinates;
        _sortValues = sortValues;
    }

    internal long Ordinal { get; }

    /// <summary>Gets complete identity rank independently of tree layout and native SQL collation.</summary>
    internal long NodeRank { get; }

    internal TNodeKey Key { get; }

    /// <summary>Gets the minimum identity rank in the complete rooted subtree.</summary>
    internal long MinimumNodeRank { get; }

    internal int SourceOrdinal { get; }
    internal long? Left { get; }
    internal long? Right { get; }
    internal int SplitAxis { get; }
    internal double SplitValue { get; }

    internal ReadOnlyMemory<double> Coordinates { get; }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal ReadOnlyMemory<object?> SortValues => _sortValues;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal IReadOnlyList<object?> SortComponents => _sortValues;
}

/// <summary>Identifies a complete stored generation within the store's bound graph and named index.</summary>
internal sealed class GraphNodeIndexStoredGeneration
{
    internal GraphNodeIndexStoredGeneration(
        Guid generation,
        long? root,
        long count
    )
    {
        Generation = generation;
        Root = root;
        Count = count;
    }

    internal Guid Generation { get; }
    internal long? Root { get; }
    internal long Count { get; }
}
