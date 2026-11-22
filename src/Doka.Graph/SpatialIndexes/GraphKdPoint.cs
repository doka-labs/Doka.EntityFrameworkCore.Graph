namespace Doka.Graph;

/// <summary>Captures one graph node and its finite Cartesian coordinates for index construction.</summary>
/// <typeparam name="TGraphKey">The complete graph identity type.</typeparam>
/// <typeparam name="TNodeKey">The complete node identity type.</typeparam>
[PublicAPI]
public sealed class GraphKdPoint<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    /// <summary>Copies coordinates so subsequent caller changes cannot alter this point.</summary>
    /// <param name="node">The complete node reference.</param>
    /// <param name="coordinates">A nonempty sequence of finite Cartesian coordinates.</param>
    public GraphKdPoint(
        NodeReference<TGraphKey, TNodeKey> node,
        ReadOnlySpan<double> coordinates
    )
    {
        node.EnsureValid();
        GraphKdDistance.Validate(coordinates);
        Node = node;
        Coordinates = coordinates.ToArray();
    }

    /// <summary>Gets the captured complete node reference.</summary>
    public NodeReference<TGraphKey, TNodeKey> Node { get; }

    /// <summary>Gets the captured coordinates, which consumers must not mutate through memory aliases.</summary>
    public ReadOnlyMemory<double> Coordinates { get; }
}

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
