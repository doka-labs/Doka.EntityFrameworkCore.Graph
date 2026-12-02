namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Publishes one completed failure only after ordered native rollback and resource cleanup.</summary>
internal static class GraphRelationalMutationBoundaryRunner
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Runs one protected unit while its provider retains authority over native evidence.</summary>
    internal static async Task<TResult> RunAsync<TUnit, TScope, TWitness, TResult>(
        TUnit unit,
        GraphRelationalMutationBoundary boundary,
        IGraphRelationalMutationScopeFactory<TScope> factory,
        CancellationToken cancellationToken,
        Exception? preparationFailure = null
    )
        where TUnit : IGraphRelationalMutationUnit<TScope, TWitness, TResult>
        where TScope : class, IGraphRelationalMutationScope<TWitness>
        where TWitness : class, IGraphRelationalMutationWitness
    {
        if (unit is null)
        {
            throw new ArgumentNullException(nameof(unit));
        }

        ArgumentNullException.ThrowIfNull(boundary);
        ArgumentNullException.ThrowIfNull(factory);
        TScope? scope = null;
        Exception? primary;
        var disposalAttempted = false;
        var promotedCleanup = false;

        try
        {
            if (preparationFailure is not null)
            {
                GraphReadCleanup.Throw(preparationFailure);
            }

            scope = await factory
                .OpenAsync(unit.Binding, unit.Execution, boundary, cancellationToken)
                .ConfigureAwait(false);

            var result = await unit
                .ExecuteAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            await unit
                .QuiesceAsync(null)
                .ConfigureAwait(false);

            await scope
                .CompleteAsync(cancellationToken)
                .ConfigureAwait(false);

            unit.Complete(scope);
            disposalAttempted = true;
            await unit
                .DisposeAsync()
                .ConfigureAwait(false);

            await scope
                .DisposeAsync()
                .ConfigureAwait(false);

            promotedCleanup = boundary.CleanupFailures.Count != 0;
            CompleteClean(boundary);

            return result;
        }
        catch (Exception failure)
        {
            primary = RecordFailure(boundary, failure);
        }

        var originating = primary
            ?? throw new InvalidOperationException("The failed native boundary has no originating exception.");

        var dispatch = ExceptionDispatchInfo.Capture(originating);
        await CaptureCleanupAsync(boundary, () => unit.QuiesceAsync(originating))
            .ConfigureAwait(false);

        if (scope is not null
            && !boundary.CompletionValidated)
        {
            await CaptureCleanupAsync(boundary, () => scope.CompensateAsync(originating, CancellationToken.None))
                .ConfigureAwait(false);
        }

        TWitness? witness = null;
        var reconciliation = GraphRelationalMutationReconciliation.Unverified;

        if (scope is not null
            && !boundary.GatesReleased)
        {
            witness = await TryWitnessAsync<TScope, TWitness>(scope, boundary)
                .ConfigureAwait(false);

            if (witness is not null)
            {
                try
                {
                    reconciliation = await unit
                        .ReconcileRollbackAsync(
                            scope,
                            witness,
                            CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch (Exception cleanup)
                {
                    boundary.RecordCleanup(cleanup);
                }
            }
        }

        if (!disposalAttempted)
        {
            await CaptureCleanupAsync(boundary, unit.DisposeAsync)
                .ConfigureAwait(false);
        }

        if (scope is not null)
        {
            // WHY: Reconciliation/stage disposal may itself change native state. A previous sample
            // or successful marker rollback cannot stand in for this last same-lease observation.
            witness = !boundary.GatesReleased
                ? await TryWitnessAsync<TScope, TWitness>(scope, boundary)
                    .ConfigureAwait(false)
                : null;

            await CaptureCleanupAsync(boundary, scope.DisposeAsync)
                .ConfigureAwait(false);
        }

        var disposition = Classify(boundary, witness, reconciliation);
        var cleanupFailures = AdditionalCleanup(boundary.CleanupFailures, originating, promotedCleanup);
        GraphFailures.AttachCompletedBoundary(originating, disposition, cleanupFailures);
        GraphOperationDiagnostics.RecordCompletedBoundary(originating);
        dispatch.Throw();

        throw new InvalidOperationException("An original native mutation failure unexpectedly returned.");
    }

    /// <summary>Publishes a successful boundary only when disposal kept no failure and released every gate.</summary>
    private static void CompleteClean(
        GraphRelationalMutationBoundary boundary
    )
    {
        if (boundary.CleanupFailures.Count != 0)
        {
            // WHY: Disposal can retain an independent failure without throwing. No receipt may
            // escape that failed boundary; only the first occurrence becomes the primary.
            GraphReadCleanup.Throw(boundary.CleanupFailures[0]);
        }

        if (!boundary.GatesReleased)
        {
            throw new InvalidOperationException("The native mutation did not release its owned gates.");
        }

        boundary.CompleteProcessPublications();
    }

    private static Exception RecordFailure(
        GraphRelationalMutationBoundary boundary,
        Exception failure
    )
    {
        var primary = boundary.PrimaryFailure ?? failure;

        if (!ReferenceEquals(primary, failure))
        {
            boundary.RecordCleanup(failure);
        }

        boundary.RecordPrimary(primary);
        boundary.RollbackProcessPublications();

        return primary;
    }

    private static async ValueTask<TWitness?> TryWitnessAsync<TScope, TWitness>(
        TScope scope,
        GraphRelationalMutationBoundary boundary
    )
        where TScope : class, IGraphRelationalMutationScope<TWitness>
        where TWitness : class, IGraphRelationalMutationWitness
    {
        try
        {
            // WHY: Failure reconciliation must observe the actual final native state even when
            // request cancellation has fired; that mandatory boundary witness cannot be abandoned.
            var witness = await scope
                .CaptureWitnessAsync(CancellationToken.None)
                .ConfigureAwait(false);

            if (witness?.AddressFailure is { } addressFailure)
            {
                boundary.RecordCleanup(addressFailure);
            }

            return witness;
        }
        catch (Exception cleanup)
        {
            boundary.RecordCleanup(cleanup);

            return null;
        }
    }

    private static async Task CaptureCleanupAsync(
        GraphRelationalMutationBoundary boundary,
        Func<ValueTask> cleanup
    )
    {
        try
        {
            await cleanup()
                .ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            boundary.RecordCleanup(failure);
        }
    }

    private static GraphRollbackDisposition Classify(
        GraphRelationalMutationBoundary boundary,
        IGraphRelationalMutationWitness? witness,
        GraphRelationalMutationReconciliation reconciliation
    )
    {
        if (witness is null
            || boundary.EntryTransactionActive is not true)
        {
            return GraphRollbackDisposition.Unknown;
        }

        if (!witness.Active)
        {
            return reconciliation is GraphRelationalMutationReconciliation.NativeHostAborted
                ? GraphRollbackDisposition.HostAlreadyRolledBack
                : GraphRollbackDisposition.Unknown;
        }

        var clean = boundary.CleanupFailures.Count == 0
            && boundary is { CloseCompleted: true, GatesReleased: true }
            && witness.AddressFailure is null;

        return clean switch
        {
            true when reconciliation is GraphRelationalMutationReconciliation.ProtectedPrefixRestored
                && boundary.HasQualifiedRollbackMarker
                && boundary is { MarkerRolledBack: true, MarkerReleased: true } =>
                GraphRollbackDisposition.ScopeRolledBackHostUsable,
            true when reconciliation is GraphRelationalMutationReconciliation.NoTouchedState
                && !boundary.EffectsMayHaveDispatched
                && (boundary.SupportsSavepoints is false
                    || boundary is { MarkerCreationAttempted: false, MarkerCreated: false }
                    || boundary is { HasQualifiedRollbackMarker: true, MarkerReleased: true }) =>
                GraphRollbackDisposition.NoRollbackNeededHostUsable,
            _ => GraphRollbackDisposition.HostRollbackRequired,
        };
    }

    private static List<Exception> AdditionalCleanup(
        IReadOnlyList<Exception> failures,
        Exception primary,
        bool removePromotedOccurrence
    )
    {
        var result = new List<Exception>(failures.Count);
        var promoted = false;

        // WHY: Keep ordered index access to retain failure order while omitting only the promoted exception occurrence.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < failures.Count; index++)
        {
            if (removePromotedOccurrence
                && !promoted
                && ReferenceEquals(failures[index], primary))
            {
                promoted = true;

                continue;
            }

            result.Add(failures[index]);
        }

        return result;
    }
}
