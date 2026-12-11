namespace Doka.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. In-process sources answer from loaded state without
// suspending. With the Doka.Graph members as Task, CoreWeightedBenchmarks allocated 9 % to 52 % more per operation over
// 288 cases (at least 28,008 B) at unchanged time.
/// <summary>Supplies exact relevance answers under the same source view and operation budget.</summary>
internal interface IGraphCostRelevance<in TNodeKey>
    where TNodeKey : notnull
{
    /// <summary>Proves whether a node can reach the target; an unfinished search never means false.</summary>
    ValueTask<bool> ContainsAsync(
        TNodeKey node,
        CancellationToken cancellationToken
    );
}
