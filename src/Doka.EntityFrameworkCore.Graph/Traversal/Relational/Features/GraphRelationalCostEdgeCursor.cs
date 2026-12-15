namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Transfers one joined structural/selected-cost page to the Core weighted batch protocol.</summary>
internal sealed class
    GraphRelationalCostEdgeCursor<TGraphKey, TNodeKey, TEdgeKey, TCost> : IGraphCostEdgeCursor<TNodeKey, TEdgeKey,
    TCost>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct
{
    private readonly IGraphFeatureEdgeCursor<TNodeKey, TEdgeKey> _cursor;
    private readonly GraphExecutionScope _execution;

    internal GraphRelationalCostEdgeCursor(
        IGraphFeatureEdgeCursor<TNodeKey, TEdgeKey> cursor,
        GraphExecutionScope execution
    )
    {
        _cursor = cursor;
        _execution = execution;
    }

    public async ValueTask<GraphCostEdgeBatch<TNodeKey, TEdgeKey, TCost>?> ReadAsync(
        CancellationToken cancellationToken
    )
    {
        var structural = await _cursor
            .ReadAsync(cancellationToken)
            .ConfigureAwait(false);

        if (structural is null)
        {
            return null;
        }

        GraphCostEdgeBatch<TNodeKey, TEdgeKey, TCost>? result = null;
        Exception? failure = null;

        try
        {
            var features = _cursor.CurrentFeatures
                ?? throw new InvalidOperationException("A weighted original batch has no selected cost projection.");

            if (features.Count != structural.Count)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.SessionChanged,
                    "The weighted projection lost its bounded original correspondence.");
            }

            result = new GraphCostEdgeBatch<TNodeKey, TEdgeKey, TCost>(_execution, structural.Count);

            for (var index = 0; index < structural.Count; index++)
            {
                var arc = structural[index];
                var values = features.Rows[index].Values;
                var hasCost = GraphRelationalCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost>.TryCost(
                    values.Length == 0
                        ? null
                        : values[0],
                    out var cost);

                result.Append(
                    arc.Neighbor,
                    arc.EdgeKey,
                    arc.Kind,
                    cost,
                    hasCost,
                    arc.IsReversed,
                    arc.IsNodeAdmitted,
                    arc.IsEdgeAdmitted,
                    arc.ExaminationAlreadyCharged);
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = GraphReadCleanup.Capture(structural, failure);

        if (failure is not null)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Capture(result, failure));
        }

        return result;
    }

    public ValueTask DisposeAsync() => _cursor.DisposeAsync();
}
