namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphEdgeWriter
{
    // WHY: Derived units such as BulkStageUnit and SelectionUnit override DisposeAsync and await their stage and
    // relation cleanup; a synchronous Dispose on this base would release only part of them, so the hierarchy offers
    // only DisposeAsync.
    /// <summary>Owns the scalar and proof resources that must outlive failure compensation.</summary>
    internal abstract partial class Unit<TGraphKey, TResult> : IMySqlGraphMutationUnit<TResult>
        where TGraphKey : notnull
    {
        private MySqlGraphMutationBoundary? _boundary;
        private bool _disposed;
        private List<IDisposable>? _ownedResources;
        private IDisposable? _retirementAdmission;
        private MySqlGraphRuntimeFacts? _runtime;

        protected Unit(
            GraphMutationBinding<TGraphKey> binding,
            CancellationToken cancellationToken,
            GraphExecutionScope? execution = null
        )
        {
            OperationBinding = binding;
            Execution = execution
                ?? MySqlGraphMutationGroup.Find(binding.HostBinding)
                    ?.Execution
                ?? new GraphExecutionScope(binding.Options, cancellationToken);
        }

        protected GraphMutationBinding<TGraphKey> OperationBinding { get; }

        protected MySqlGraphWriteProtection? Protection { get; set; }
        protected GraphMutationValues.Claims? Claims { get; set; }
        protected MySqlGraphNativeProofGuard? SourceGuard { get; private set; }

        /// <inheritdoc />
        public GraphBinding Binding => OperationBinding.HostBinding;

        /// <inheritdoc />
        public GraphExecutionScope Execution { get; }

        /// <inheritdoc />
        public abstract ValueTask<TResult> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        );

        /// <inheritdoc />
        public ValueTask QuiesceAsync(
            Exception? primary
        )
        {
            var admission = _retirementAdmission;
            _retirementAdmission = null;
            admission?.Dispose();

            return ValueTask.CompletedTask;
        }

        /// <inheritdoc />
        public virtual async ValueTask<MySqlGraphMutationReconciliation> ReconcileRollbackAsync(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationBoundary boundary,
            MySqlGraphMutationWitness witness,
            CancellationToken cleanupCancellationToken
        )
        {
            witness.RequireFor(scope);

            if (_runtime is { } runtime
                && MySqlGraphMutationBoundaryRunner.IsQualifiedNativeHostAbort(scope, boundary, witness, runtime))
            {
                return MySqlGraphMutationReconciliation.NativeHostAborted;
            }

            var proof = SourceGuard is null
                ? MySqlGraphMutationReconciliation.NoTouchedState
                : await SourceGuard
                    .ReconcileRollbackAsync(scope, boundary, witness, cleanupCancellationToken)
                    .ConfigureAwait(false);

            var protection = Protection?.ReconcileRollback() ?? MySqlGraphProtectionRollback.Unverified;

            if (!witness.Active
                || witness.AddressFailure is not null
                || proof is MySqlGraphMutationReconciliation.Unverified
                || protection is not MySqlGraphProtectionRollback.NativeLocksRetained)
            {
                return MySqlGraphMutationReconciliation.Unverified;
            }

            return boundary.EffectsMayHaveDispatched
                ? MySqlGraphMutationReconciliation.ProtectedPrefixRestored
                : MySqlGraphMutationReconciliation.NoTouchedState;
        }

        /// <inheritdoc />
        public virtual void Complete(
            MySqlGraphMutationScope scope
        )
        {
            if (!scope.Boundary.CompletionValidated)
            {
                throw Invalid("A local original unit cannot complete before its actual native boundary.");
            }

            SourceGuard?.Complete(scope);
        }

        /// <inheritdoc />
        public virtual ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return ValueTask.CompletedTask;
            }

            _disposed = true;
            Exception? failure = null;
            Release(_retirementAdmission);
            _retirementAdmission = null;

            if (_ownedResources is { } owners)
            {
                for (var index = owners.Count - 1; index >= 0; index--)
                {
                    Release(owners[index]);
                }

                Execution.Release(owners.Count);
                _ownedResources = null;
            }

            Release(Claims);
            Claims = null;
            Release(SourceGuard);
            SourceGuard = null;
            Release(Protection);
            Protection = null;
            GraphReadCleanup.Throw(failure);

            return ValueTask.CompletedTask;

            void Release(
                IDisposable? owner
            )
            {
                try
                {
                    owner?.Dispose();
                }
                catch (Exception cleanup)
                {
                    if (_boundary is { } boundary)
                    {
                        if (boundary.PrimaryFailure is not null
                            || failure is not null)
                        {
                            boundary.RecordCleanup(cleanup);
                        }
                        else
                        {
                            failure = cleanup;
                        }
                    }
                    else
                    {
                        failure ??= cleanup;
                    }
                }
            }
        }

        /// <summary>Adopts actual native protection before later endpoint or identity resolution may fail.</summary>
        protected void OwnProtection(
            MySqlGraphWriteProtection protection
        )
        {
            if (Protection is { } existing
                && !ReferenceEquals(existing, protection))
            {
                throw Invalid("An operation cannot replace its already adopted native protection.");
            }

            Protection = protection;
        }

        /// <summary>Retains an actual child capability through complete outer compensation and completion.</summary>
        protected void Own(
            IDisposable owner
        )
        {
            ArgumentNullException.ThrowIfNull(owner);
            ObjectDisposedException.ThrowIf(_disposed, this);
            var reserved = false;

            try
            {
                Execution.Retain(1);
                reserved = true;
                (_ownedResources ??= []).Add(owner);
            }
            catch (Exception primary)
            {
                var cleanup = GraphReadCleanup.Capture(owner, null);

                if (reserved)
                {
                    Execution.Release(1);
                }

                if (cleanup is not null
                    && _boundary is { } boundary)
                {
                    boundary.RecordCleanup(cleanup);
                }

                GraphReadCleanup.Throw(primary);

                throw;
            }
        }

        /// <summary>Captures actual engine facts before a current locking-source failure can abort the Host.</summary>
        protected async Task ReadRuntimeAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            MySqlGraphMutationGroup
                .Find(Binding)
                ?.RequireGraph(OperationBinding);

            _boundary = scope.Boundary;
            _runtime = await scope
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>Ends before-observation admission without affecting the no-proof reference route.</summary>
        protected void SealSourceBefore() => SourceGuard?.SealSourceBefore();
    }
}
