namespace Doka.Graph;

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
