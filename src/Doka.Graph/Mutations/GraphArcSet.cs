namespace Doka.Graph;

/// <summary>Describes the complete orientations of one original edge without storing its keys.</summary>
/// <remarks>
/// Index zero preserves the original source and target. Only an undirected nonself edge also has
/// index one, which reverses them. The default value is empty and has no readable orientation.
/// </remarks>
internal readonly struct GraphArcSet
{
    private readonly byte _count;

    private GraphArcSet(
        byte count
    )
    {
        _count = count;
    }

    /// <summary>Gets the complete arc count; zero denotes an uninitialized, empty value.</summary>
    internal int Count => _count;

    /// <summary>Validates the original edge and derives its complete orientation set.</summary>
    /// <param name="rules">The graph definition's shared structural rules.</param>
    /// <param name="kind">The original edge's structural kind.</param>
    /// <param name="isSelf">Endpoint equality already qualified by the bound provider or mapping.</param>
    /// <returns>One original orientation, plus its reverse only for an undirected nonself edge.</returns>
    internal static GraphArcSet Create(
        GraphRules rules,
        EdgeKind kind,
        bool isSelf
    )
    {
        ArgumentNullException.ThrowIfNull(rules);
        rules.ValidateEdge(kind, isSelf);

        // WHY: Orientation alone needs a count, not copied keys, a comparer or a per-edge array.
        return new GraphArcSet(
            (byte)(kind is EdgeKind.Undirected && !isSelf
                ? 2
                : 1));
    }

    /// <summary>Reports whether an existing arc reverses the original endpoints.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index" /> is outside this set.</exception>
    internal bool IsReversed(
        int index
    )
    {
        if ((uint)index >= _count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        return index is 1;
    }
}
