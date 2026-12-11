namespace Doka.EntityFrameworkCore.Graph;

// WHY: TCost binds the request to its cost type; executors infer their typed cost source from it.
// ReSharper disable UnusedTypeParameter
internal sealed class GraphCostRequest<TGraphKey, TNodeKey, TEdgeKey, TCost>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCost : struct

// ReSharper restore UnusedTypeParameter
{
    internal GraphCostRequest(
        GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> read,
        string name,
        bool signed,
        TNodeKey source,
        TNodeKey target,
        CostQueryOperation operation
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        if (!Enum.IsDefined(operation))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        Read = read;
        Name = name;
        Signed = signed;
        Source = source;
        Target = target;
        Operation = operation;
    }

    internal GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> Read { get; }
    internal string Name { get; }
    internal bool Signed { get; }
    internal TNodeKey Source { get; }
    internal TNodeKey Target { get; }
    private CostQueryOperation Operation { get; }
    internal bool Exploratory => Operation is CostQueryOperation.ExploreMinimum;
}
