namespace Doka.EntityFrameworkCore.Graph;

internal sealed record GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
    GraphMutationBinding<TGraphKey> Binding,
    IEnumerable<TInput>? Source,
    IAsyncEnumerable<TInput>? AsyncSource,
    IQueryable<TInput>? Query,
    Expression<Func<TInput, GraphBulkInput<TNodeKey, TEdgeKey, TData, TCorrelation>>> Normalize,
    GraphData<TData>? Mapping,
    bool Named
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCorrelation : notnull;
