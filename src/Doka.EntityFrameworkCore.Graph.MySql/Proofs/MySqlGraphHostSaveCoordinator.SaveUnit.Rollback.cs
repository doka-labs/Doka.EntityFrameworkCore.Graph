namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostSaveCoordinator
{
    private sealed partial class SaveUnit
    {
        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var failure = ReleaseOwned(null);

            if (_reservedResolved != 0)
            {
                var reserved = _reservedResolved;
                _reservedResolved = 0;
                failure = MySqlGraphMutationCleanup.Release(_scope!.Boundary, Execution, reserved, failure);
            }

            failure = ReleaseParticipation(failure);
            failure = Disposed(_plan, failure);
            _observations.Clear();
            _effects.Clear();
            _effectByEntry.Clear();
            _bindings.Clear();
            GraphReadCleanup.Throw(failure);
        }

        /// <inheritdoc />
        public ValueTask QuiesceAsync(
            Exception? primary
        )
        {
            var attempt = _attempt;
            _attempt = null;
            Exception? failure = null;

            if (attempt is not null)
            {
                try
                {
                    _state!.Release(attempt);
                }
                catch (Exception cleanup)
                {
                    Append(cleanup);

                    try
                    {
                        attempt.Dispose();
                    }
                    catch (Exception additional)
                    {
                        Append(additional);
                    }
                }
            }

            try
            {
                _owner?.EndEfChild();
            }
            catch (Exception cleanup)
            {
                Append(cleanup);
            }

            if (_participation is { } participation)
            {
                _participation = null;

                try
                {
                    if (_participationBound)
                    {
                        _participationBound = false;
                        _state!.ReleaseNativeParticipation(participation);
                    }
                    else
                    {
                        participation.Dispose();
                    }
                }
                catch (Exception cleanup)
                {
                    Append(cleanup);

                    try
                    {
                        participation.Dispose();
                    }
                    catch (Exception additional)
                    {
                        Append(additional);
                    }
                }
            }

            GraphReadCleanup.Throw(failure);

            return ValueTask.CompletedTask;

            void Append(
                Exception cleanup
            )
            {
                var boundary = _scope!.Boundary;

                if (boundary.PrimaryFailure is not null)
                {
                    boundary.RecordCleanup(cleanup);
                }
                else
                {
                    failure = cleanup;
                    boundary.RecordPrimary(cleanup);
                }
            }
        }

        /// <inheritdoc />
        public async ValueTask<MySqlGraphMutationReconciliation> ReconcileRollbackAsync(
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

            var proof = _proofProtected && _guard is { } guard
                ? await guard
                    .ReconcileRollbackAsync(scope, boundary, witness, cleanupCancellationToken)
                    .ConfigureAwait(false)
                : MySqlGraphMutationReconciliation.NoTouchedState;

            var adjacency = _adjacency?.ReconcileRollback() ?? true;

            if (proof is MySqlGraphMutationReconciliation.NativeHostAborted)
            {
                return proof;
            }

            if (!witness.Active
                || witness.AddressFailure is not null
                || !adjacency
                || proof is MySqlGraphMutationReconciliation.Unverified)
            {
                return MySqlGraphMutationReconciliation.Unverified;
            }

            return boundary.EffectsMayHaveDispatched
                ? MySqlGraphMutationReconciliation.ProtectedPrefixRestored
                : MySqlGraphMutationReconciliation.NoTouchedState;
        }

        /// <inheritdoc />
        public void Complete(
            MySqlGraphMutationScope scope
        )
        {
            if (_proofProtected)
            {
                _guard!.Complete(scope);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();

            return ValueTask.CompletedTask;
        }

        /// <summary>Disposes adjacency, guard, effects, absences and resolutions in reverse ownership order.</summary>
        private Exception? ReleaseOwned(
            Exception? failure
        )
        {
            failure = Disposed(_adjacency, failure);
            _adjacency = null;
            failure = Disposed(_guard, failure);
            _guard = null;

            for (var index = _effects.Count - 1; index >= 0; index--)
            {
                failure = Disposed(_effects[index], failure);
            }

            for (var index = _ownerAbsences.Count - 1; index >= 0; index--)
            {
                failure = Disposed(_ownerAbsences[index], failure);
            }

            _ownerAbsences.Clear();
            _excluded.Clear();

            for (var index = _domainResolutions.Count - 1; index >= 0; index--)
            {
                failure = Disposed(_domainResolutions[index], failure);
            }

            _domainResolutions.Clear();
            _resolvedInputs.Clear();

            return failure;
        }

        private Exception? ReleaseParticipation(
            Exception? failure
        )
        {
            if (_participation is not { } participation)
            {
                return failure;
            }

            _participation = null;

            try
            {
                if (_participationBound)
                {
                    _participationBound = false;
                    _state!.ReleaseNativeParticipation(participation);
                }
                else
                {
                    participation.Dispose();
                }
            }
            catch (Exception cleanup)
            {
                failure = Appended(cleanup, failure);

                try
                {
                    // WHY: A revoked/replaced scoped slot cannot retain this operation's
                    // otherwise untransferred native membership. Disposal is identity-safe.
                    participation.Dispose();
                }
                catch (Exception additional)
                {
                    failure = Appended(additional, failure);
                }
            }

            return failure;
        }

        private Exception? Disposed(
            IDisposable? resource,
            Exception? failure
        )
        {
            try
            {
                resource?.Dispose();

                return failure;
            }
            catch (Exception cleanup)
            {
                return Appended(cleanup, failure);
            }
        }
    }
}
