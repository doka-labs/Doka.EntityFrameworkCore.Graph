namespace Doka.Graph;

/// <summary>Describes one node of a particular immutable k-d index snapshot.</summary>
/// <typeparam name="TGraphKey">The complete graph identity type.</typeparam>
/// <typeparam name="TNodeKey">The complete node identity type.</typeparam>
[PublicAPI]
public readonly struct GraphKdNode<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    internal GraphKdNode(
        int ordinal,
        int? left,
        int? right,
        int axis,
        NodeReference<TGraphKey, TNodeKey> node,
        ReadOnlyMemory<double> coordinates
    )
    {
        Ordinal = ordinal;
        Left = left;
        Right = right;
        Axis = axis;
        Node = node;
        Coordinates = coordinates;
    }

    /// <summary>Gets the node's ordinal, stable only within this snapshot.</summary>
    public int Ordinal { get; }

    /// <summary>Gets the lower child's ordinal, or null at a missing child.</summary>
    public int? Left { get; }

    /// <summary>Gets the upper child's ordinal, or null at a missing child.</summary>
    public int? Right { get; }

    /// <summary>Gets the zero-based splitting axis.</summary>
    public int Axis { get; }

    /// <summary>Gets the graph node whose coordinate defines the splitting plane.</summary>
    public NodeReference<TGraphKey, TNodeKey> Node { get; }

    /// <summary>Gets this node's captured coordinates; the axis coordinate is the splitting value.</summary>
    public ReadOnlyMemory<double> Coordinates { get; }

    /// <summary>Gets whether the node is a leaf containing its one captured point.</summary>
    public bool IsLeaf => Left is null && Right is null;
}
