namespace Doka.Graph.Tests;

/// <summary>Checks acquisition, cleanup, async suspension and exploratory proof boundaries adversarially.</summary>
public sealed partial class GraphReadOwnershipTests
{
    // WHY: These literal inputs are only read or copied; sharing avoids per-case array allocations.
    private static readonly int[] s_nodesZeroOne = [0, 1];
    private static readonly int[] s_nodesZeroOneTwo = [0, 1, 2];

    private static async ValueTask<GraphEdgeBatch<int, int>> CopyObservedBatchAsync(
        GraphExecutionScope scope,
        CancellationToken cancellationToken
    )
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        using var input = new GraphEdgeBatch<int, int>(scope, 2);
        input.Append(1, 11, EdgeKind.Directed);
        input.Append(2, 12, EdgeKind.Directed);
        var output = new GraphEdgeBatch<int, int>(scope, 4);

        try
        {
            CopyObservedRows(input, output);

            return output;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Capture(output, primary));

            throw;
        }
    }

    private static void CopyObservedRows(
        GraphEdgeBatch<int, int> input,
        GraphEdgeBatch<int, int> output
    )
    {
        for (var index = 0; index < input.Count; index++)
        {
            ref readonly var row = ref input[index];
            output.Append(
                row.Neighbor,
                row.EdgeKey,
                row.Kind,
                row.IsReversed,
                row.IsNodeAdmitted,
                row.IsEdgeAdmitted,
                row.ExaminationAlreadyCharged);
        }
    }
}
