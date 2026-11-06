namespace Doka.Graph;

/// <summary>Projects one oriented original edge and its effective native cost in the same bounded row.</summary>
internal readonly struct GraphCostArc<TNodeKey, TEdgeKey, TCost>
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct
{
    /// <summary>Constructs a complete row only after its concrete batch has reserved capacity.</summary>
    internal GraphCostArc(
        TNodeKey neighbor,
        TEdgeKey edgeKey,
        EdgeKind kind,
        TCost cost,
        bool hasCost,
        bool isReversed,
        bool isNodeAdmitted,
        bool isEdgeAdmitted,
        bool examinationAlreadyCharged
    )
    {
        Structural = new GraphArc<TNodeKey, TEdgeKey>(
            neighbor,
            edgeKey,
            kind,
            isReversed,
            isNodeAdmitted,
            isEdgeAdmitted,
            examinationAlreadyCharged);

        Cost = cost;
        HasCost = hasCost;
    }

    /// <summary>The immutable structural facts, borrowed directly without copying a complete projection.</summary>
    internal readonly GraphArc<TNodeKey, TEdgeKey> Structural;

    /// <summary>Gets the mapped value, meaningful only when HasCost is true.</summary>
    internal TCost Cost { get; }

    /// <summary>Gets whether the effective mapping supplied a value, including an explicit zero.</summary>
    internal bool HasCost { get; }
}
