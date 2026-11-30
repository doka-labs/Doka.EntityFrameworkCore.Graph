namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalMutationExecutor
{
    internal override Task<GraphRemoveBatchReceipt> ExecuteSelectionAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphEdgeSelection<TGraphKey, TNodeKey, TEdgeKey> selection,
        CancellationToken cancellationToken
    ) => RunAsync(
        selection.Binding,

        // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
        // that type.
        // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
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

            var relation = staged.Result<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>();
            var raw = (IQueryable<Dictionary<string, object>>)relation.Raw;
            var row = relation.Selector.Parameters[0];
            var sequence = GraphRelationalProjection.Property(row, staged.RowMetadata.FindProperty("Sequence")!);
            var constructor = typeof(GraphSelectionMutationRow<TGraphKey, TNodeKey, TEdgeKey>)
                .GetConstructors()
                .Single();

            var selector = Expression.Lambda<Func<Dictionary<string, object>,
                GraphSelectionMutationRow<TGraphKey, TNodeKey, TEdgeKey>>>(
                Expression.New(
                    constructor,
                    relation.Selector.Body,
                    sequence),
                row);

            long after = 0;
            long removed = 0;

            while (true)
            {
                store.Execution.Checkpoint(callbackCancellationToken);
                var query = raw

                    // WHY: ReadAsync fully materializes this query before the next page advances after.
                    // ReSharper disable once AccessToModifiedClosure
                    .Where(value => EF.Property<long>(value, "Sequence") > after)
                    .OrderBy(value => EF.Property<long>(value, "Sequence"))
                    .Take(128)
                    .Select(selector);

                using var page = await GraphRelationalRows<GraphSelectionMutationRow<TGraphKey, TNodeKey, TEdgeKey>>
                    .ReadAsync(query, store.Execution, 128, callbackCancellationToken)
                    .ConfigureAwait(false);

                if (page is null
                    || page.Count == 0)
                {
                    break;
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

                    after = actual.Sequence;
                }
            }

            return new GraphRemoveBatchReceipt(removed);
        },
        cancellationToken);
}

/// <summary>Retains one staged selected edge and its hidden native continuation coordinate.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record GraphSelectionMutationRow<TGraphKey, TNodeKey, TEdgeKey>(
    EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Edge,
    long Sequence
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;
