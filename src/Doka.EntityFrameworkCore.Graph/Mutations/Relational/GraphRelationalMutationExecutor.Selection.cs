namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalMutationExecutor
{
    internal override Task<GraphRemoveBatchReceipt> ExecuteSelectionAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphEdgeSelection<TGraphKey, TNodeKey, TEdgeKey> selection,
        CancellationToken cancellationToken
    ) => RunAsync(
        selection.Binding,
        async (store, callbackCancellationToken) =>
        {
            await store
                .RequireVersionsAsync(
                    selection.Binding.VersionPreconditions,
                    GraphVersionRole.Instance,
                    null,
                    callbackCancellationToken)
                .ConfigureAwait(false);

            await store
                .PrepareDatabaseBeforeImagesAsync(callbackCancellationToken)
                .ConfigureAwait(false);

            var staged = await OwnAsync(
                    await GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                        .OpenAsync(
                            selection.CreateReadRequest(),
                            store.ReadPlatform,
                            store.ReadPlatform.WorkspaceDialect,
                            store.ReadSession,
                            callbackCancellationToken)
                        .ConfigureAwait(false))
                .ConfigureAwait(false);

            long removed = 0;
            var pages = GraphSelectionMutationRow<TGraphKey, TNodeKey, TEdgeKey>.ReadPagesAsync(
                staged,
                store.Execution,
                callbackCancellationToken);

            var plan = GraphIndependentEdgePlan.Resolve(
                selection.Binding,
                store.Execution,
                _active?.Direct is not null);

            if (plan is not null
                && store is GraphRelationalDbMutationStore native
                && !await native
                    .AllowsIndependentEdgesAsync(plan, callbackCancellationToken)
                    .ConfigureAwait(false))
            {
                plan = null;
            }

            await foreach (var page in pages

                // WHY: ReadPagesAsync already receives the same token. Keep enumeration cancellation explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(callbackCancellationToken)
                .ConfigureAwait(false))
            {
                if (plan is not null
                    && store is GraphRelationalDbMutationStore database)
                {
                    await database
                        .DeleteSelectionAsync(plan, page, selection.Binding.Graph.Key, callbackCancellationToken)
                        .ConfigureAwait(false);

                    Changed();
                    removed = checked(removed + page.Count);

                    continue;
                }

                for (var index = 0; index < page.Count; index++)
                {
                    var actual = page[index];
                    var receipt = await RemoveAsync(
                            store,
                            new GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey>(
                                selection.Binding.WithoutVersion(),
                                actual.Edge.Key,
                                default),
                            callbackCancellationToken)
                        .ConfigureAwait(false);

                    if (receipt.Outcome is GraphRemoveOutcome.Removed)
                    {
                        removed = checked(removed + 1);
                    }
                }
            }

            return new GraphRemoveBatchReceipt(removed);
        },
        cancellationToken);
}
