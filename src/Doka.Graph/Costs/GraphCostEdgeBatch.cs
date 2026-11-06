namespace Doka.Graph;

/// <summary>
/// Owns bounded weighted rows using the same reservation and lifetime authority as structural batches.
/// </summary>
internal sealed class GraphCostEdgeBatch<TNodeKey, TEdgeKey, TCost>
    : GraphProjectionBatch<GraphCostArc<TNodeKey, TEdgeKey, TCost>>
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct
{
    /// <summary>Creates an empty owned bounded weighted batch.</summary>
    internal GraphCostEdgeBatch(
        GraphExecutionScope execution,
        int capacity
    ) : base(execution, capacity) { }

    /// <summary>Reserves before constructing the complete projection, preserving absent cost values.</summary>
    internal void Append(
        TNodeKey neighbor,
        TEdgeKey edgeKey,
        EdgeKind kind,
        TCost cost,
        bool hasCost = true,
        bool isReversed = false,
        bool isNodeAdmitted = true,
        bool isEdgeAdmitted = true,
        bool examinationAlreadyCharged = false
    )
    {
        ReserveRow();

        try
        {
            CommitRow(
                new GraphCostArc<TNodeKey, TEdgeKey, TCost>(
                    neighbor,
                    edgeKey,
                    kind,
                    cost,
                    hasCost,
                    isReversed,
                    isNodeAdmitted,
                    isEdgeAdmitted,
                    examinationAlreadyCharged));
        }
        catch (Exception primary)
        {
            CancelRow(primary);

            throw;
        }
    }
}
