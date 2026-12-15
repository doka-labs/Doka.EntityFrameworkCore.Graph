namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Adapts index callbacks to the actual native mutation executor without owning Host commits.</summary>
internal interface IGraphNodeIndexLifecycleExecutor
{
    /// <summary>Borrows the qualified writer session while keeping Host transaction completion with the Host.</summary>
    Task<TResult> RunNodeIndexAsync<TGraphKey, TResult>(
        GraphMutationBinding<TGraphKey> binding,
        GraphNodeIndexDescriptor index,
        [InstantHandle(RequireAwait = true)]
        Func<GraphRelationalReadSession, GraphRelationalMutationBoundary, CancellationToken, ValueTask<TResult>> action,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull;
}
