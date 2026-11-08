namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphEdgeWriter
{
    internal static Task<GraphRemoveBatchReceipt> RemoveSelectionAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphEdgeSelection<TGraphKey, TNodeKey, TEdgeKey> selection,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationGroup.RunCompositeAsync(
        selection.Binding,
        async callbackCancellationToken =>
        {
            var owner = new SelectionUnit<TGraphKey, TNodeKey, TEdgeKey>(selection, callbackCancellationToken);
            var relation = await MySqlGraphMutationBoundaryRunner
                .RunAsync(owner, callbackCancellationToken)
                .ConfigureAwait(false);

            var result = relation.Result<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>();
            var removed = 0L;
            var offset = 0;

            while (true)
            {
                owner.Execution.Checkpoint(callbackCancellationToken);
                var batch = await result
                    .Query
                    .Skip(offset)
                    .Take(128)
                    .ToListAsync(callbackCancellationToken)
                    .ConfigureAwait(false);

                if (batch.Count == 0)
                {
                    break;
                }

                owner.Execution.Retain(batch.Count);

                try
                {
                    // WHY: RemoveSelectionAsync walks batch in stored order, completing each native operation
                    // before advancing.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var index = 0; index < batch.Count; index++)
                    {
                        var reference = batch[index];
                        var receipt = await RemoveAsync(
                                new GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey>(
                                    selection.Binding.WithoutVersion(),
                                    reference.Key,
                                    GraphValue.Specified<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>(reference)),
                                callbackCancellationToken)
                            .ConfigureAwait(false);

                        if (receipt.Outcome is GraphRemoveOutcome.Removed)
                        {
                            removed++;
                        }
                    }
                }
                finally
                {
                    owner.Execution.Release(batch.Count);
                }

                offset = checked(offset + batch.Count);
            }

            return new GraphRemoveBatchReceipt(removed);
        },
        cancellationToken);

    private sealed class SelectionUnit<TGraphKey, TNodeKey, TEdgeKey>
        : Unit<TGraphKey, MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphEdgeSelection<TGraphKey, TNodeKey, TEdgeKey> _selection;
        private MySqlGraphWriteProtection.MaintenanceScope? _inspection;
        private MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>? _relation;

        internal SelectionUnit(
            GraphEdgeSelection<TGraphKey, TNodeKey, TEdgeKey> selection,
            CancellationToken cancellationToken
        ) : base(selection.Binding, cancellationToken)
        {
            _selection = selection;
        }

        public override async ValueTask<MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            await ReadRuntimeAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            await ProtectSourceClosureAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            _inspection = await MySqlGraphWriteProtection
                .InspectAsync(
                    scope,
                    Binding,
                    OperationBinding.Graph.Key,
                    [],
                    SourceGuard,
                    cancellationToken)
                .ConfigureAwait(false);

            Protection = _inspection.Protection;
            await MySqlGraphVersions
                .RequireAsync(
                    scope,
                    Protection,
                    OperationBinding,
                    GraphVersionRole.Instance,
                    OperationBinding.Graph.Key,
                    cancellationToken)
                .ConfigureAwait(false);

            var request = _selection.CreateReadRequest();
            _relation = await MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>
                .CaptureAsync(
                    request,
                    scope,
                    Protection,
                    cancellationToken)
                .ConfigureAwait(false);

            SealSourceBefore();
            await VerifyProofsAsync(null, cancellationToken)
                .ConfigureAwait(false);

            return _relation;
        }

        public override async ValueTask DisposeAsync()
        {
            var failure = await GraphReadCleanup
                .CaptureAsync(_relation, null)
                .ConfigureAwait(false);

            failure = GraphReadCleanup.Capture(_inspection, failure);

            try
            {
                await base
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                failure = GraphReadCleanup.Combine(failure, cleanup);
            }

            GraphReadCleanup.Throw(failure);
        }
    }
}
