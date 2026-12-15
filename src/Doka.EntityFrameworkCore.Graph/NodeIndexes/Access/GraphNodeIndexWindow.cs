namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Pairs the qualified index seek codec with its bounded page and aggregate reader.</summary>
internal sealed record GraphNodeIndexWindow<TResult>(
    Type[] Types,
    Func<GraphPageRequest, GraphExecutionScope, CancellationToken, Task<GraphPage<TResult>>> Read
);
