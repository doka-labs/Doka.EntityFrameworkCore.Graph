namespace Doka.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. In-process sources answer from loaded state without
// suspending. With the Doka.Graph members as Task, CoreWeightedBenchmarks allocated 9 % to 52 % more per operation over
// 288 cases (at least 28,008 B) at unchanged time.
/// <summary>Reads bounded weighted projections without returning an open native reader.</summary>
internal interface IGraphCostEdgeCursor<TNodeKey, TEdgeKey, TCost> : IAsyncDisposable
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct
{
    /// <summary>Returns a nonempty owned batch, or null EOF without allocating an end batch.</summary>
    ValueTask<GraphCostEdgeBatch<TNodeKey, TEdgeKey, TCost>?> ReadAsync(
        CancellationToken cancellationToken
    );
}
