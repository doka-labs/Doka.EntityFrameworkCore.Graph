namespace Doka.Graph;

/// <summary>Reconstructs only a requested stable timed witness, preserving its parents until transfer.</summary>
internal static class GraphJourneyReconstruction
{
    internal static GraphJourney<TGraphKey, TNodeKey, TEdgeKey> Create<TGraphKey, TNodeKey, TEdgeKey>(
        GraphReference<TGraphKey> graph,
        GraphJourneyStateStore<TNodeKey, TEdgeKey> state,
        int target,
        DateTime reference,
        GraphExecutionScope execution
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        state.ObserveOwnership(GraphJourneyOwnershipBoundary.BeforeOutput);
        var index = target;
        var length = 0;

        while (state.Parent(index) >= 0)
        {
            execution.Checkpoint();

            if (length == int.MaxValue)
            {
                throw new GraphJourneyException(GraphJourneyFailureReason.WitnessNotRepresentable);
            }

            execution.Observations?.RecordWork(GraphObservationMetric.ReconstructionLinksScanned);
            length++;
            index = state.Parent(index);
        }

        var start = state.Borrow(index)
            .Node.Inspection.CanonicalKey;

        execution.Retain(length, GraphRetainedRole.TimedOutputStep);
        GraphJourneyStep<TGraphKey, TNodeKey, TEdgeKey>[]? steps = null;

        try
        {
            steps = new GraphJourneyStep<TGraphKey, TNodeKey, TEdgeKey>[length];
            index = target;

            // WHY: Walking predecessors backward fills the destination backward to preserve forward journey order.
            for (var offset = length - 1; offset >= 0; offset--)
            {
                execution.Checkpoint();
                ref readonly var child = ref state.Borrow(index);
                var parentIndex = state.Parent(index);
                ref readonly var parent = ref state.Borrow(parentIndex);
                var traversal = new GraphStep<TGraphKey, TNodeKey, TEdgeKey>(
                    graph,
                    parent.Node.Inspection.CanonicalKey,
                    child.Node.Inspection.CanonicalKey,
                    child.Edge,
                    child.Kind,
                    child.IsReversed);

                steps[offset] = new GraphJourneyStep<TGraphKey, TNodeKey, TEdgeKey>(
                    traversal,
                    new DateTime(
                        parent.IsInitial
                            ? child.Departure
                            : parent.Arrival,
                        DateTimeKind.Utc),
                    new DateTime(child.Departure, DateTimeKind.Utc),
                    new DateTime(child.Arrival, DateTimeKind.Utc));

                execution.Observations?.RecordWork(GraphObservationMetric.OutputStepsConstructed);
                index = parentIndex;
            }

            execution.Checkpoint();

            return new GraphJourney<TGraphKey, TNodeKey, TEdgeKey>(
                new NodeReference<TGraphKey, TNodeKey>(graph, start),
                reference,
                steps);
        }
        catch (Exception primary)
        {
            if (steps is not null)
            {
                Array.Clear(steps);
                execution.Observations?.RecordWork(GraphObservationMetric.OutputStepsCleared, steps.Length);
            }

            GraphReadCleanup.Throw(
                GraphReadCleanup.Release(
                    execution,
                    length,
                    primary,
                    GraphRetainedRole.TimedOutputStep));

            throw;
        }
    }
}
