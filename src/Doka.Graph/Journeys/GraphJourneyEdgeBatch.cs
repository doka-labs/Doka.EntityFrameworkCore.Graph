namespace Doka.Graph;

/// <summary>Uses the common projection reserve/commit owner for optional temporal edge reads.</summary>
internal sealed class GraphJourneyEdgeBatch<TNodeKey, TEdgeKey>
    : GraphProjectionBatch<GraphJourneyEdgeFacts<TNodeKey, TEdgeKey>>
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphJourneyEdgeBatch(
        GraphExecutionScope execution,
        int capacity
    ) : base(execution, capacity) { }

    internal void Append(
        TNodeKey neighbor,
        TEdgeKey edgeKey,
        EdgeKind kind,
        bool isReversed,
        bool isNodeAdmitted,
        bool isEdgeAdmitted,
        GraphJourneyNodeFacts<TNodeKey> target,
        TimeSpan? constantDuration,
        IGraphDurationContributionSource? durationSource = null,
        IGraphJourneyAvailabilitySource? availability = null,
        GraphEdgeAvailabilityRule? availabilityRule = null,
        bool examinationAlreadyCharged = false
    )
    {
        ReserveRow();

        try
        {
            CommitRow(
                new GraphJourneyEdgeFacts<TNodeKey, TEdgeKey>(
                    new GraphArc<TNodeKey, TEdgeKey>(
                        neighbor,
                        edgeKey,
                        kind,
                        isReversed,
                        isNodeAdmitted,
                        isEdgeAdmitted,
                        examinationAlreadyCharged),
                    target,
                    constantDuration,
                    durationSource,
                    availability,
                    availabilityRule));
        }
        catch (Exception primary)
        {
            CancelRow(primary);

            throw;
        }
    }
}
