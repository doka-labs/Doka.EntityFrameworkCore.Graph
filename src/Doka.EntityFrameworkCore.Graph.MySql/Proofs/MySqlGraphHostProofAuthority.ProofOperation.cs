namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostProofAuthority
{
    /// <summary>Starts a charged journal on this actual frame without creating a second transaction ledger.</summary>
    internal ProofOperation BeginProofOperation(
        FrameRegistration frame,
        GraphExecutionScope execution
    )
    {
        Validate(frame);

        if (!ObservedEfBirth
            || !frame.Scope.Execution.SharesExecution(execution))
        {
            throw Invalid("Host proof preparation requires this frame's actual early native authority.");
        }

        List<ProofProgress>? existing;
        long retained = 0;

        lock (_gate)
        {
            RequireCurrent();
            existing = _proofs;

            if (existing is not null)
            {
                // WHY: Count every retained owner with checked arithmetic before reserving the new proof operation.
                // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                for (var index = 0; index < existing.Count; index++)
                {
                    retained = checked(retained + existing[index].RetainedCount);
                }
            }
        }

        // WHY: Charge the complete retained cohort on every consuming execution, not only its new
        // domains. Many small saves cannot bypass the effective simultaneous-state limit.
        return new ProofOperation(this, frame, execution, existing, retained);
    }

    /// <summary>Owns a frame-local journal and budget reservations over this authority's scalar ledger.</summary>
    internal sealed class ProofOperation : IDisposable
    {
        private readonly List<ProofProgress.BeforeImage> _before = [];
        private readonly List<ProofProgress> _candidates;
        private readonly GraphExecutionScope _execution;
        private readonly FrameRegistration _frame;
        private readonly MySqlGraphHostProofAuthority _owner;
        private bool _disposed;
        private bool _finished;
        private long _reserved;

        internal ProofOperation(
            MySqlGraphHostProofAuthority owner,
            FrameRegistration frame,
            GraphExecutionScope execution,
            List<ProofProgress>? existing,
            long retained
        )
        {
            _owner = owner;
            _frame = frame;
            _execution = execution;
            execution.Retain(retained);

            try
            {
                // WHY: This proof snapshot uses List's direct count-aware copy constructor.
                // ReSharper disable once UseCollectionExpression
                _candidates = existing is null
                    ? []
                    : new List<ProofProgress>(existing);

                _reserved = retained;
            }
            catch
            {
                execution.Release(retained);

                throw;
            }
        }

        internal IReadOnlyList<ProofProgress> Candidates => _candidates;

        /// <summary>Releases only this consuming execution's journal reservations.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (!_finished)
            {
                _owner.Retire();
            }

            _before.Clear();
            _candidates.Clear();
            var reserved = _reserved;
            _reserved = 0;
            _execution.Release(reserved);
        }

        /// <summary>Records current native proof values after their baseline comparison succeeds.</summary>
        internal ProofProgress Remember(
            GraphModelDescriptor definition,
            GraphHostReadProofDescriptor proof,
            MySqlGraphHostProofStore.CurrentComponent version,
            MySqlGraphHostProofStore.CurrentComponent incarnation
        )
        {
            Check();
            Reserve(7L + version.Owner.Properties.Count + incarnation.Owner.Properties.Count);
            var progress = new ProofProgress(version, incarnation);
            var before = new ProofProgress.BeforeImage(progress, added: true);
            progress.AddCoverage(definition, proof);

            // WHY: The reversible journal must own the entry before the native epoch publishes it.
            // An allocation failure cannot leave a ledger addition without its before-image.
            _before.Add(before);
            _candidates.Add(progress);

            lock (_owner._gate)
            {
                _owner.RequireCurrent();
                (_owner._proofs ??= []).Add(progress);
            }

            return progress;
        }

        /// <summary>
        /// Records a genuinely created selected owner without inventing an ordinary snapshot baseline.
        /// </summary>
        internal void RememberWithoutBaseline(
            GraphModelDescriptor definition,
            GraphHostReadProofDescriptor proof,
            MySqlGraphHostProofStore.CurrentComponent version,
            MySqlGraphHostProofStore.CurrentComponent incarnation
        )
        {
            Check();
            Reserve(7L + version.Owner.Properties.Count + incarnation.Owner.Properties.Count);
            var progress = new ProofProgress(version, incarnation, hasBaseline: false);
            var before = new ProofProgress.BeforeImage(progress, added: true);
            progress.AddCoverage(definition, proof);
            _before.Add(before);
            _candidates.Add(progress);

            lock (_owner._gate)
            {
                _owner.RequireCurrent();
                (_owner._proofs ??= []).Add(progress);
            }
        }

        /// <summary>Reuses compatible complete coverage, never reminting B from an own current stamp.</summary>
        internal void Use(
            ProofProgress progress,
            GraphModelDescriptor definition,
            GraphHostReadProofDescriptor proof
        )
        {
            Check();

            if (!_candidates.Contains(progress))
            {
                throw Invalid("A proof journal cannot consume another native authority's progress.");
            }

            Touch(progress);

            if (!progress.HasCoverage(definition, proof))
            {
                if (progress.Published)
                {
                    throw Invalid("An already touched native owner cannot acquire an unproved new coverage baseline.");
                }

                Reserve(1);
                progress.AddCoverage(definition, proof);
            }
        }

        /// <summary>Publishes only the real producer's verified native successor under the original B.</summary>
        internal void Advance(
            ProofProgress progress,
            MySqlGraphHostProofStore.CurrentComponent version,
            MySqlGraphHostProofStore.CurrentComponent incarnation,
            bool nativeSuccessorChanged
        )
        {
            Check();
            Touch(progress);
            var nextVersion = version.Value;
            var nextIncarnation = incarnation.Value;

            lock (_owner._gate)
            {
                _owner.RequireCurrent();
                progress.Advance(nextVersion, nextIncarnation, nativeSuccessorChanged);
            }
        }

        /// <summary>Journals a producer-verified absent lifetime while retaining its rollback predecessor.</summary>
        internal void Retire(
            ProofProgress progress
        )
        {
            Check();
            Touch(progress);

            lock (_owner._gate)
            {
                _owner.RequireCurrent();
                progress.Retire();
            }
        }

        /// <summary>Seals actual progress only after the shared scope validated its native completion.</summary>
        internal void Complete(

            // WHY: Sealing requires this frame's own scope with a validated completion.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            MySqlGraphMutationScope scope
        )
        {
            if (!ReferenceEquals(scope, _frame.Scope)
                || !scope.Boundary.CompletionValidated)
            {
                throw Invalid("A proof journal requires its actual completed native boundary.");
            }

            _finished = true;
        }

        /// <summary>Restores the touched prefix after protected rollback and native liveness evidence.</summary>
        internal bool Restore(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationBoundary boundary,
            MySqlGraphMutationWitness witness,
            MySqlGraphMutationReconciliation protection
        )
        {
            witness.RequireFor(scope);

            if (!ReferenceEquals(scope, _frame.Scope)
                || !ReferenceEquals(boundary, scope.Boundary)
                || protection is not MySqlGraphMutationReconciliation.ProtectedPrefixRestored
                || !witness.Active
                || witness.AddressFailure is not null
                || witness.Database != _owner._database
                || !boundary.FinalIdentityVerified
                || !boundary.CloseCompleted
                || boundary.CleanupFailures.Count != 0
                || (boundary.EffectsMayHaveDispatched && (!boundary.MarkerRolledBack || !boundary.MarkerReleased))
                || !_owner.Matches(scope.Lease.NativeConnection, scope.Lease.NativeTransaction!))
            {
                _owner.Retire();
                _finished = true;

                return false;
            }

            lock (_owner._gate)
            {
                if (_owner._retired)
                {
                    _finished = true;

                    return false;
                }

                for (var index = _before.Count - 1; index >= 0; index--)
                {
                    var before = _before[index];

                    if (before.Added)
                    {
                        _owner._proofs?.Remove(before.Progress);
                    }
                    else
                    {
                        before.Progress.Restore(before);
                    }
                }
            }

            _finished = true;

            return true;
        }

        private void Touch(
            ProofProgress progress
        )
        {
            if (_before.All(before => !ReferenceEquals(before.Progress, progress)))
            {
                Reserve(3);
                _before.Add(new ProofProgress.BeforeImage(progress, added: false));
            }
        }

        private void Reserve(
            long count
        )
        {
            _execution.Retain(count);
            _reserved = checked(_reserved + count);
        }

        private void Check()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _owner.Validate(_frame);
            _execution.Checkpoint();
        }
    }
}
