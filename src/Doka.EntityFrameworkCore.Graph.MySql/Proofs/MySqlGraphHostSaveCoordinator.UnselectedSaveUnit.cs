namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostSaveCoordinator
{
    /// <summary>Lends a native command child when the immutable model selects no graph proof footprint.</summary>
    private sealed class UnselectedSaveUnit : IMySqlGraphMutationUnit<int>, IMySqlGraphHostSaveUnit, IDisposable
    {
        private readonly MySqlGraphMutationGroup _group;
        private readonly Func<CancellationToken, Task<int>> _saveChanges;

        private MySqlGraphRuntimeFacts? _runtime;

        public UnselectedSaveUnit(
            MySqlGraphMutationGroup group,
            Func<CancellationToken, Task<int>> saveChanges
        )
        {
            _group = group;
            _saveChanges = saveChanges;
        }

        public void Dispose() { }

        public bool HasSelectedWrites => false;
        public GraphBinding Binding => _group.Scope.Binding;
        public GraphExecutionScope Execution => _group.Execution;

        public async ValueTask<int> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            if (!ReferenceEquals(scope, _group.Scope)
                || !GraphModelMapping.GetHostProofIndex(Binding.Context.Model)
                    .IsEmpty)
            {
                throw new InvalidOperationException("The unselected native save lost its exact empty model footprint.");
            }

            scope.Validate(cancellationToken);
            _runtime = await scope
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            scope.Boundary.RecordPossibleEffect();
            using var loan = scope.Lease.ObserveEfQueryExecution();
            var result = await _saveChanges(cancellationToken)
                .ConfigureAwait(false);

            scope.Validate(cancellationToken);

            return result;
        }

        public ValueTask QuiesceAsync(
            Exception? primary
        ) => ValueTask.CompletedTask;

        public ValueTask<MySqlGraphMutationReconciliation> ReconcileRollbackAsync(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationBoundary boundary,
            MySqlGraphMutationWitness witness,
            CancellationToken cancellationToken
        )
        {
            // WHY: This unselected unit only interprets the cleanup witness; other contract branches perform IO.

            witness.RequireFor(scope);

            if (_runtime is { } runtime
                && MySqlGraphMutationBoundaryRunner.IsQualifiedNativeHostAbort(
                    scope,
                    boundary,
                    witness,
                    runtime))
            {
                return ValueTask.FromResult(MySqlGraphMutationReconciliation.NativeHostAborted);
            }

            var restored = ReferenceEquals(scope, _group.Scope)
                && witness is { Active: true, AddressFailure: null }
                && boundary is
                {
                    HasQualifiedRollbackMarker: true,
                    MarkerRolledBack: true,
                    MarkerReleased: true,
                    FinalIdentityVerified: true,
                    CleanupFailures.Count: 0,
                };

            return ValueTask.FromResult(
                restored
                    ? MySqlGraphMutationReconciliation.ProtectedPrefixRestored
                    : MySqlGraphMutationReconciliation.Unverified);
        }

        public void Complete(
            MySqlGraphMutationScope scope
        )
        {
            if (!ReferenceEquals(scope, _group.Scope)
                || !scope.Boundary.CompletionValidated)
            {
                throw new InvalidOperationException("The unselected native save has not completed its actual frame.");
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();

            return ValueTask.CompletedTask;
        }
    }
}
