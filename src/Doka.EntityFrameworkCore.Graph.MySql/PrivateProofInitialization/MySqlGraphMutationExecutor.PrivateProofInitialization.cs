namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationExecutor : IGraphPrivateProofInitializationExecutor
{
    public GraphSupport InspectPrivateProofInitializationSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphAdjacencyRebuild.InspectSupport<TGraphKey, TNodeKey, TEdgeKey>(
        binding,
        GraphMaintenanceOperation.InitializePrivateProofs);

    public Task<GraphPrivateProofInitializationReceipt<TGraphKey>> InitializePrivateProofsAsync<
        TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (binding.Restricted)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "Private-proof initialization requires the complete unrestricted graph state.");
        }

        return MySqlGraphMutationBoundaryRunner.RunAsync(
            new InitializationUnit<TGraphKey, TNodeKey, TEdgeKey>(binding, cancellationToken),
            cancellationToken);
    }

    private sealed class InitializationUnit<TGraphKey, TNodeKey, TEdgeKey>
        : MySqlGraphEdgeWriter.Unit<TGraphKey, GraphPrivateProofInitializationReceipt<TGraphKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private MySqlGraphPrivateProofInitializationScope? _initialization;

        internal InitializationUnit(
            GraphMutationBinding<TGraphKey> binding,
            CancellationToken cancellationToken
        )
            : base(binding, cancellationToken) { }

        public override async ValueTask<GraphPrivateProofInitializationReceipt<TGraphKey>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            await ReadRuntimeAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            _initialization = new MySqlGraphPrivateProofInitializationScope(
                scope,
                Binding,
                OperationBinding.GraphInstance);

            Own(_initialization);
            await _initialization
                .ProtectAsync(cancellationToken)
                .ConfigureAwait(false);

            using var translation = _initialization.Activate();
            Protection = await MySqlGraphWriteProtection
                .InitializeVersionProtectionAsync(
                    scope,
                    Binding,
                    OperationBinding.Graph.Key,
                    this,
                    _initialization,
                    cancellationToken)
                .ConfigureAwait(false);

            using var acquisition = Protection.BorrowVersionScope();
            var counts = await MySqlGraphVersions
                .InitializeAsync(Protection, cancellationToken)
                .ConfigureAwait(false);

            await _initialization
                .PublishCreatedOwnersAsync(cancellationToken)
                .ConfigureAwait(false);

            using var validation = await MySqlGraphAdjacencyValidation
                .InspectAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    OperationBinding,
                    acquisition,
                    new GraphValidationOptions
                    {
                        Areas = GraphValidationAreas.VersionProofs,
                        MaximumFindings = 0,
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            if (!validation.Report.IsValid)
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The complete initialized private proof state did not pass native owner validation.");
            }

            return new GraphPrivateProofInitializationReceipt<TGraphKey>(
                OperationBinding.Graph,
                counts.Initialized,
                counts.Existing);
        }

        public override void Complete(
            MySqlGraphMutationScope scope
        )
        {
            base.Complete(scope);
            _initialization?.Complete(scope);
        }

        public override async ValueTask<MySqlGraphMutationReconciliation> ReconcileRollbackAsync(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationBoundary boundary,
            MySqlGraphMutationWitness witness,
            CancellationToken cleanupCancellationToken
        )
        {
            var protection = await base
                .ReconcileRollbackAsync(scope, boundary, witness, cleanupCancellationToken)
                .ConfigureAwait(false);

            return _initialization?.ReconcileRollback(scope, boundary, witness, protection) ?? protection;
        }
    }
}
