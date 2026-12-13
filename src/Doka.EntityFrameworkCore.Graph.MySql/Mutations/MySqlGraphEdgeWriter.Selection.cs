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

            var removed = 0L;
            var pages = GraphSelectionMutationRow<TGraphKey, TNodeKey, TEdgeKey>
                .ReadPagesAsync(relation, owner.Execution, callbackCancellationToken);

            var plan = GraphIndependentEdgePlan.Resolve(
                selection.Binding,
                owner.Execution,
                MySqlGraphMutationGroup.Find(selection.Binding.HostBinding)
                    ?.CaptureDirect is true);

            if (plan is not null
                && !await owner
                    .AllowsPageAsync(plan, callbackCancellationToken)
                    .ConfigureAwait(false))
            {
                plan = null;
            }

            await foreach (var batch in pages

                // WHY: ReadPagesAsync already receives the same token. Keep enumeration cancellation explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(callbackCancellationToken)
                .ConfigureAwait(false))
            {
                if (plan is not null)
                {
                    await owner
                        .DeleteSelectionAsync(plan, batch, callbackCancellationToken)
                        .ConfigureAwait(false);

                    removed = checked(removed + batch.Count);

                    continue;
                }

                for (var index = 0; index < batch.Count; index++)
                {
                    var reference = batch[index].Edge;
                    var receipt = await RemoveAsync(
                            new GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey>(
                                selection.Binding.WithoutVersion(),
                                reference.Key,
                                GraphValue.Specified(reference)),
                            callbackCancellationToken)
                        .ConfigureAwait(false);

                    if (receipt.Outcome is GraphRemoveOutcome.Removed)
                    {
                        removed++;
                    }
                }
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
                    OperationBinding.GraphInstance,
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

        internal Task<bool> AllowsPageAsync(
            GraphIndependentEdgePlan plan,
            CancellationToken cancellationToken
        ) => MySqlGraphIndependentEdgeCheck.AllowsAsync(
            Protection ?? throw Invalid("A selected delete lost its native protection."),
            plan,
            cancellationToken);

        /// <summary>Deletes only complete protected owners admitted by the frozen selection.</summary>
        internal async Task DeleteSelectionAsync(
            GraphIndependentEdgePlan plan,
            GraphRelationalRows<GraphSelectionMutationRow<TGraphKey, TNodeKey, TEdgeKey>> page,
            CancellationToken cancellationToken
        )
        {
            var protection = Protection ?? throw Invalid("A selected delete lost its native protection.");
            var scope = protection.Frame;
            RequireAtomicEffects(scope);
            MySqlGraphWriterSourceQuery.ValidatePhysicalShape(plan.Source.Metadata);
            var table = new MySqlGraphMutationTable(
                plan.Source.Metadata,
                Binding.Context.GetService<ISqlGenerationHelper>());

            var parameters = new List<MySqlGraphParameter>(page.Count + 1)
            {
                new("graph", plan.Graph.GetRelationalTypeMapping(), OperationBinding.Graph.Key, false),
            };

            var mapping = plan.Edge.GetRelationalTypeMapping();
            var keys = new string[page.Count];

            for (var index = 0; index < keys.Length; index++)
            {
                var name = "edge" + index.ToString(CultureInfo.InvariantCulture);
                parameters.Add(new MySqlGraphParameter(name, mapping, page[index].Edge.Key, false));
                keys[index] = "@" + name;
            }

            var predicate = $$"""
                {{table.Column(plan.Graph)}} = @graph
                AND {{table.Column(plan.Edge)}} IN ({{string.Join(", ", keys)}})
                """;

            protection.BeforeEffect();
            var affected = await MySqlGraphCommand
                .ExecuteAsync(
                    scope.Lease,
                    Execution,
                    $$"""DELETE FROM {{table.Address}} WHERE {{predicate}}""",
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            if (affected != page.Count)
            {
                throw Invalid("A selected delete did not remove the complete set of protected original owners.");
            }

            await RequireDeletedAsync(protection, table, predicate, parameters, cancellationToken)
                .ConfigureAwait(false);

            MySqlGraphMutationGroup.MarkChanged(scope);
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
