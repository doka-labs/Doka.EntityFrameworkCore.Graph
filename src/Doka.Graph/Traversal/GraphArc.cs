namespace Doka.Graph;

/// <summary>Stores the narrow facts needed to examine one oriented original edge from an expanded node.</summary>
internal readonly struct GraphArc<TNodeKey, TEdgeKey>
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Constructs a reserved projection; public references are deferred to requested output.</summary>
    internal GraphArc(
        TNodeKey neighbor,
        TEdgeKey edgeKey,
        EdgeKind kind,
        bool isReversed,
        bool isNodeAdmitted,
        bool isEdgeAdmitted,
        bool examinationAlreadyCharged
    )
    {
        ArgumentNullException.ThrowIfNull(neighbor);
        ArgumentNullException.ThrowIfNull(edgeKey);
        EdgeKindRules.Validate(kind, nameof(kind));

        Neighbor = neighbor;
        EdgeKey = edgeKey;
        Kind = kind;
        IsReversed = isReversed;
        IsNodeAdmitted = isNodeAdmitted;
        IsEdgeAdmitted = isEdgeAdmitted;
        ExaminationAlreadyCharged = examinationAlreadyCharged;
    }

    /// <summary>Gets the qualified canonical neighbor key.</summary>
    internal TNodeKey Neighbor { get; }

    /// <summary>Gets the original complete edge identity, including for an undirected reverse orientation.</summary>
    internal TEdgeKey EdgeKey { get; }

    /// <summary>Gets the original edge's structural kind.</summary>
    internal EdgeKind Kind { get; }

    /// <summary>Gets whether this traversal orientation opposes the original stored endpoints.</summary>
    internal bool IsReversed { get; }

    /// <summary>Gets the projected node-admission fact without an extra host read.</summary>
    internal bool IsNodeAdmitted { get; }

    /// <summary>Gets the projected edge-admission fact without hiding rejected transition work.</summary>
    internal bool IsEdgeAdmitted { get; }

    /// <summary>Gets whether the source already charged this exact transition to the same execution.</summary>
    internal bool ExaminationAlreadyCharged { get; }
}

/// <summary>Owns shared transition accounting, original-edge validation, orientation and admission.</summary>
internal static class GraphArcRules
{
    /// <summary>Examines rejected transitions too, acquiring work before any graph or admission validation.</summary>
    internal static bool Admit<TNodeKey, TEdgeKey>(
        GraphRules rules,
        IEqualityComparer<TNodeKey> comparer,
        TNodeKey current,
        GraphTraversalDirection direction,
        in GraphArc<TNodeKey, TEdgeKey> arc,
        GraphExecutionScope execution
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (arc.ExaminationAlreadyCharged)
        {
            execution.Checkpoint();
        }
        else
        {
            execution.AcquireTransition();
        }

        rules.ValidateEdge(
            arc.IsReversed
                ? arc.Neighbor
                : current,
            arc.IsReversed
                ? current
                : arc.Neighbor,
            arc.Kind,
            comparer);

        if (arc.Kind is EdgeKind.Directed
            && arc.IsReversed != direction is GraphTraversalDirection.Reverse)
        {
            throw new InvalidOperationException("The source projected a directed edge in the wrong orientation.");
        }

        return arc is { IsNodeAdmitted: true, IsEdgeAdmitted: true };
    }
}
