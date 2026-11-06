namespace Doka.Graph;

/// <summary>Owns structural projections using the same lifetime authority as weighted batches.</summary>
internal sealed class GraphEdgeBatch<TNodeKey, TEdgeKey>
    : GraphProjectionBatch<GraphArc<TNodeKey, TEdgeKey>>
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Reserves administration before allocating bounded empty projection capacity.</summary>
    internal GraphEdgeBatch(
        GraphExecutionScope execution,
        int capacity
    ) : base(execution, capacity) { }

    /// <summary>Reserves before constructing a complete projection from scalar provider values.</summary>
    internal void Append(
        TNodeKey neighbor,
        TEdgeKey edgeKey,
        EdgeKind kind,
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
                new GraphArc<TNodeKey, TEdgeKey>(
                    neighbor,
                    edgeKey,
                    kind,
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
