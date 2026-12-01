namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphEdgeWriter
{
    private sealed class BulkStageUnit<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>
        : Unit<TGraphKey, MySqlGraphBulkInputStage<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull
    {
        private readonly bool _references;
        private readonly GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> _request;
        private MySqlGraphWriteProtection.MaintenanceScope? _inspection;
        private MySqlGraphBulkInputStage<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>? _stage;

        internal BulkStageUnit(
            GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
            bool references,
            CancellationToken cancellationToken
        ) : base(request.Binding, cancellationToken)
        {
            _request = request;
            _references = references;
        }

        public override async ValueTask<MySqlGraphBulkInputStage<TGraphKey, TNodeKey, TEdgeKey, TInput, TData,
            TCorrelation>> ExecuteAsync(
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

            _stage = new MySqlGraphBulkInputStage<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
                scope,
                _request,
                _references);

            await _stage
                .FillAsync(Protection, cancellationToken)
                .ConfigureAwait(false);

            SealSourceBefore();
            await VerifyProofsAsync(null, cancellationToken)
                .ConfigureAwait(false);

            return _stage;
        }

        public override async ValueTask DisposeAsync()
        {
            Exception? failure = null;

            try
            {
                if (_stage is not null)
                {
                    await _stage
                        .DisposeAsync()
                        .ConfigureAwait(false);
                }
            }
            catch (Exception cleanup)
            {
                failure = cleanup;
            }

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
