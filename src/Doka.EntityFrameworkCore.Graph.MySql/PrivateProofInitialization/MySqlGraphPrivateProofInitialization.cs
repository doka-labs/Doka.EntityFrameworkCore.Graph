namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphVersions
{
    /// <summary>Initializes only absent actual owners and verifies every selected component afterward.</summary>
    internal static async ValueTask<(long Initialized, long Existing)> InitializeAsync(
        MySqlGraphWriteProtection protection,
        CancellationToken cancellationToken
    )
    {
        var initialized = 0L;
        var existing = 0L;
        using var scope = protection.BorrowVersionScope();
        using var features = new MySqlGraphFeatureSource(scope);
        var populations = new MySqlGraphObservedRelations(scope);
        await using var populationsDisposal = populations.ConfigureAwait(false);

        // WHY: InitializeAsync walks protection.Descriptor.Sources in stored order, completing each native operation
        // before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < protection.Descriptor.Sources.Count; index++)
        {
            var source = protection.Descriptor.Sources[index];
            if (source.PrivateProofs is null)
            {
                continue;
            }

            var binding = GraphPrivateProofSchema.Bind(protection.Descriptor, source);
            using var stored = scope.OpenProofSource(binding);
            using var domains = await MySqlGraphPrivateProofDomains
                .OpenAsync(
                    scope,
                    binding,
                    stored.Columns,
                    cancellationToken)
                .ConfigureAwait(false);

            using var current = features.Open(source);
            while (true)
            {
                using var page = await current
                    .ReadAsync(MySqlGraphAdjacencyValidation.BatchSize, cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    break;
                }

                await UsePrivateOwnerPageAsync(
                        scope,
                        features,
                        stored,
                        domains,
                        populations,
                        page,
                        InitializeOwnerAsync,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        if (protection.Descriptor.PrivateInstanceProofs is not null)
        {
            await UsePrivateAsync(protection, null, InitializeOwnerAsync, cancellationToken)
                .ConfigureAwait(false);
        }

        return (initialized, existing);

        async ValueTask InitializeOwnerAsync(
            GraphPrivateProofSchema.Binding binding,
            MySqlGraphMutationTable table,
            MySqlGraphPhysicalSource.PointGroup point,
            MySqlGraphPhysicalSource.Page? current,
            CancellationToken operationCancellationToken
        )
        {
            if (current is null)
            {
                await WritePrivateAsync(
                        protection,
                        binding,
                        table,
                        point,
                        null,
                        initialize: true,
                        operationCancellationToken)
                    .ConfigureAwait(false);

                initialized = checked(initialized + 1);
            }
            else
            {
                // WHY: InitializeAsync checks binding.Components in stored order and stops at the first invalid
                // coordinate.
                // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                for (var component = 0; component < binding.Components.Count; component++)
                {
                    if (current.IsNull(0, binding.Components[component], protection.Frame))
                    {
                        throw Invalid("Existing private proof components must be complete before initialization.");
                    }
                }

                existing = checked(existing + 1);
            }
        }
    }
}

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
