namespace Doka.Graph;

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
