namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphNativeProofGuard
{
    /// <summary>Consumes actual retained protection and journal before-images after shared compensation.</summary>
    internal async ValueTask<MySqlGraphMutationReconciliation> ReconcileRollbackAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationBoundary boundary,
        MySqlGraphMutationWitness witness,
        CancellationToken cleanupCancellationToken
    )
    {
        witness.RequireFor(scope);

        if (!ReferenceEquals(scope, _scope)
            || !ReferenceEquals(boundary, _scope.Boundary))
        {
            throw Invariant("A native proof guard cannot reconcile another operation's boundary.");
        }

        var completed = _stage is Stage.Completed or Stage.Disposed;

        if (_stage is not Stage.Disposed)
        {
            _stage = Stage.Compensated;
        }

        if (_facts is { } facts
            && MySqlGraphMutationBoundaryRunner.IsQualifiedNativeHostAbort(scope, boundary, witness, facts))
        {
            Authority.Retire();

            return MySqlGraphMutationReconciliation.NativeHostAborted;
        }

        if (completed)
        {
            Authority.Retire();

            return MySqlGraphMutationReconciliation.Unverified;
        }

        var protection = MySqlGraphMutationReconciliation.NoTouchedState;

        if (_protection is not null)
        {
            var locks = await _protection
                .ReconcileRollbackAsync(scope, boundary, witness, cleanupCancellationToken)
                .ConfigureAwait(false);

            protection = locks is MySqlGraphHostProtectionRollback.NativeLocksRetained
                ? MySqlGraphMutationReconciliation.ProtectedPrefixRestored
                : MySqlGraphMutationReconciliation.Unverified;
        }

        // WHY: Recheck the owner-held array on each iteration; disposal clears and replaces this proof state.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _domainResolutions.Length; index++)
        {
            var restored = _domainResolutions[index]
                .ReconcileRollback(scope, boundary, witness);

            if (restored is not MySqlGraphHostProtectionRollback.NativeLocksRetained)
            {
                protection = MySqlGraphMutationReconciliation.Unverified;
                break;
            }

            if (protection is MySqlGraphMutationReconciliation.NoTouchedState)
            {
                protection = MySqlGraphMutationReconciliation.ProtectedPrefixRestored;
            }
        }

        // WHY: Recheck the owner-held array on each iteration; disposal clears and replaces this proof state.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _ownerAbsences.Length; index++)
        {
            var restored = await _ownerAbsences[index]
                .ReconcileRollbackAsync(scope, boundary, witness, cleanupCancellationToken)
                .ConfigureAwait(false);

            if (restored is not MySqlGraphHostProtectionRollback.NativeLocksRetained)
            {
                protection = MySqlGraphMutationReconciliation.Unverified;
            }
            else if (protection is MySqlGraphMutationReconciliation.NoTouchedState)
            {
                protection = MySqlGraphMutationReconciliation.ProtectedPrefixRestored;
            }
        }

        if (_journal is null)
        {
            return protection;
        }

        return _journal.Restore(scope, boundary, witness, protection)
            ? MySqlGraphMutationReconciliation.ProtectedPrefixRestored
            : MySqlGraphMutationReconciliation.Unverified;
    }

    /// <summary>Seals only the shared boundary's actual validated completion.</summary>
    internal void Complete(
        MySqlGraphMutationScope scope
    )
    {
        if (!ReferenceEquals(scope, _scope)
            || _stage is not Stage.Verified)
        {
            throw Invariant("A native proof guard cannot seal another operation.");
        }

        if (_journal is { } journal)
        {
            journal.Complete(scope);
        }
        else if ((_domainResolutions.Length == 0 && _ownerAbsences.Length == 0)
            || !scope.Boundary.CompletionValidated)
        {
            throw Invariant("Native owner absence requires its actual completed native boundary.");
        }

        _stage = Stage.Completed;
    }
}
