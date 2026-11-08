namespace Doka.Graph;

/// <summary>Projects one requested stable predecessor chain into one owned final path.</summary>
internal static class GraphPathReconstruction
{
    /// <summary>Reconstructs exact weighted history using the same owned structural step representation.</summary>
    internal static GraphPath<TGraphKey, TNodeKey, TEdgeKey> Create<
        TGraphKey, TNodeKey, TEdgeKey, TCost, TExact, TArithmetic>(
        GraphReference<TGraphKey> graph,
        GraphWeightedState<TNodeKey, TEdgeKey, TCost, TExact, TArithmetic> state,
        int targetIndex,
        GraphExecutionScope execution
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCost : struct
        where TExact : struct
        where TArithmetic : struct, IGraphCostArithmetic<TCost, TExact>
    {
        var length = 0;
        var index = targetIndex;

        while (state.Parent(index) >= 0)
        {
            execution.Checkpoint();
            length = checked(length + 1);
            index = state.Parent(index);
        }

        var start = state.Node(index);
        execution.Retain(length);
        GraphStep<TGraphKey, TNodeKey, TEdgeKey>[]? steps = null;

        try
        {
            steps = new GraphStep<TGraphKey, TNodeKey, TEdgeKey>[length];
            index = targetIndex;

            // WHY: Walking predecessors backward fills the destination backward to preserve forward path order.
            for (var offset = length - 1; offset >= 0; offset--)
            {
                execution.Checkpoint();
                var parent = state.Parent(index);
                steps[offset] = new GraphStep<TGraphKey, TNodeKey, TEdgeKey>(
                    graph,
                    state.Node(parent),
                    state.Node(index),
                    state.Edge(index),
                    state.Kind(index),
                    state.IsReversed(index));

                index = parent;
            }

            execution.Checkpoint();

            return new GraphPath<TGraphKey, TNodeKey, TEdgeKey>(
                new NodeReference<TGraphKey, TNodeKey>(graph, start),
                steps);
        }
        catch (Exception primary)
        {
            if (steps is not null)
            {
                Array.Clear(steps);
            }

            GraphReadCleanup.Throw(GraphReadCleanup.Release(execution, length, primary));

            throw;
        }
    }

    /// <summary>Reserves the entire output witness before materializing any public step.</summary>
    internal static GraphPath<TGraphKey, TNodeKey, TEdgeKey> Create<TGraphKey, TNodeKey, TEdgeKey>(
        GraphReference<TGraphKey> graph,
        GraphSearchState<TNodeKey, TEdgeKey> state,
        int targetIndex,
        GraphExecutionScope execution
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var length = 0;
        var index = targetIndex;

        while (state.Witness(index)
                .ParentIndex
            >= 0)
        {
            execution.Checkpoint();
            length = checked(length + 1);
            index = state.Witness(index)
                .ParentIndex;
        }

        var start = state.Witness(index)
            .NodeKey;

        execution.Retain(length);
        GraphStep<TGraphKey, TNodeKey, TEdgeKey>[]? steps = null;

        try
        {
            steps = new GraphStep<TGraphKey, TNodeKey, TEdgeKey>[length];
            index = targetIndex;

            // WHY: Walking predecessors backward fills the destination backward to preserve forward path order.
            for (var offset = length - 1; offset >= 0; offset--)
            {
                execution.Checkpoint();
                var witness = state.Witness(index);
                var parent = state.Witness(witness.ParentIndex);
                steps[offset] = new GraphStep<TGraphKey, TNodeKey, TEdgeKey>(
                    graph,
                    parent.NodeKey,
                    witness.NodeKey,
                    witness.EdgeKey,
                    witness.Kind,
                    witness.IsReversed);

                index = witness.ParentIndex;
            }

            execution.Checkpoint();

            return new GraphPath<TGraphKey, TNodeKey, TEdgeKey>(
                new NodeReference<TGraphKey, TNodeKey>(graph, start),
                steps);
        }
        catch (Exception primary)
        {
            if (steps is not null)
            {
                Array.Clear(steps);
            }

            var failure = GraphReadCleanup.Release(execution, length, primary);
            GraphReadCleanup.Throw(failure);

            throw;
        }
    }
}
