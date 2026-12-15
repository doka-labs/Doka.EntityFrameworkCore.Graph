namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalMutationExecutor : IGraphNodeIndexLifecycleExecutor
{
    /// <inheritdoc />
    public Task<TResult> RunNodeIndexAsync<TGraphKey, TResult>(
        GraphMutationBinding<TGraphKey> binding,
        GraphNodeIndexDescriptor index,
        [InstantHandle(RequireAwait = true)]
        Func<GraphRelationalReadSession, GraphRelationalMutationBoundary, CancellationToken, ValueTask<TResult>> action,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull => RunAsync(
        binding,
        async (store, currentCancellationToken) =>
        {
            await store
                .PreparePrivateEffectsAsync(currentCancellationToken)
                .ConfigureAwait(false);

            return await action(store.ReadSession, store.Boundary, currentCancellationToken)
                .ConfigureAwait(false);
        },
        cancellationToken);
}
