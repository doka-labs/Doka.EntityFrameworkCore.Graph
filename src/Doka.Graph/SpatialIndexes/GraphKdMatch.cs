namespace Doka.Graph;

/// <summary>Identifies one exact spatial match and its rounded Euclidean distance.</summary>
/// <typeparam name="TGraphKey">The complete graph identity type.</typeparam>
/// <typeparam name="TNodeKey">The complete node identity type.</typeparam>
[PublicAPI]
public readonly struct GraphKdMatch<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    internal GraphKdMatch(
        NodeReference<TGraphKey, TNodeKey> node,
        ReadOnlyMemory<double> coordinates,
        double? distance
    )
    {
        Node = node;
        Coordinates = coordinates;
        Distance = distance;
    }

    /// <summary>Gets the matching complete node reference.</summary>
    public NodeReference<TGraphKey, TNodeKey> Node { get; }

    /// <summary>Gets coordinates belonging to the captured index, not a current Host projection.</summary>
    public ReadOnlyMemory<double> Coordinates { get; }

    /// <summary>Gets the rounded distance, null for a box query, or positive infinity on distance overflow.</summary>
    public double? Distance { get; }
}
