namespace Doka.Graph;

/// <summary>Owns a stable path together with its exactly projected native winning or candidate cost.</summary>
/// <remarks>
/// The native cost profile is long or decimal; this container does not add numeric extension behavior.
/// </remarks>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete canonical node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete original edge key.</typeparam>
/// <typeparam name="TCost">The selected native long or decimal cost type.</typeparam>
[PublicAPI]
public sealed class GraphCostPath<TGraphKey, TNodeKey, TEdgeKey, TCost>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct
{
    /// <summary>Takes ownership of the existing structural witness without copying its steps.</summary>
    internal GraphCostPath(
        GraphPath<TGraphKey, TNodeKey, TEdgeKey> path,
        TCost cost
    )
    {
        Path = path;
        Cost = cost;
    }

    /// <summary>Gets the stable original-edge witness.</summary>
    public GraphPath<TGraphKey, TNodeKey, TEdgeKey> Path { get; }

    /// <summary>Gets the exact native cost of this route; a candidate alone does not prove minimality.</summary>
    public TCost Cost { get; }

    /// <summary>Gets the number of traversed original edges.</summary>
    public int Count => Path.Count;
}
