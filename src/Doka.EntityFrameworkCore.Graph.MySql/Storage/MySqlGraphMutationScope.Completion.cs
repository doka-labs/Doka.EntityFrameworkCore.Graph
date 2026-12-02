namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationScope
{
    ValueTask IGraphRelationalMutationScope<MySqlGraphMutationWitness>.CompleteAsync(
        CancellationToken cancellationToken
    ) => new(CompleteAsync(cancellationToken));

    ValueTask IGraphRelationalMutationScope<MySqlGraphMutationWitness>.CompensateAsync(
        Exception primary,
        CancellationToken cleanupCancellationToken
    ) => new(CompensateAsync(primary, cleanupCancellationToken));

    /// <summary>Establishes the one marker after a real completed protection read and before any effect.</summary>
    internal async Task EstablishRollbackMarkerAsync(
        MySqlGraphNativeProtectionRead read,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (!ReferenceEquals(_pendingNativeObservation, read))
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The native rollback boundary requires its owning pending protection completion.");
        }

        if (Boundary.ProtectionEstablished)
        {
            read.Consume(this);
            RequireEstablishedBoundary();

            return;
        }

        Boundary.EstablishProtection(this, read);

        if (Boundary.SupportsSavepoints is false)
        {
            // WHY: This accepted fallback leaves full-unit failure recovery with the Host.
            // It never fabricates a local marker or a restored-prefix outcome.
            return;
        }

        var diagnostics = Lease.Context.GetService<IDiagnosticsLogger<DbLoggerCategory.Database.Transaction>>()
                as MySqlGraphNativeMarkerDiagnostics
            ?? throw new InvalidOperationException("The actual native marker diagnostics are unavailable.");

        using var call = diagnostics.Observe(this, MySqlGraphNativeMarkerAction.Create);
        Boundary.BeginMarkerCreation(this);
        _state = State.EstablishingMarker;

        try
        {
            using var observation = ObserveMarker();
            await CurrentTransaction()
                .CreateSavepointAsync(MarkerName, cancellationToken)
                .ConfigureAwait(false);

            call.RequireCompleted();
            _state = State.Active;
            Validate(cancellationToken);
            Boundary.EstablishMarker(this);
        }
        catch
        {
            _state = State.MarkerFailed;

            throw;
        }
    }

    /// <summary>Releases the marker, verifies native activity and closes the owned open reference.</summary>
    /// <remarks>The gates remain held until the outer owner has consumed the final evidence and disposes.</remarks>
    internal async Task CompleteAsync(
        CancellationToken cancellationToken
    )
    {
        RequireActive();
        RejectPendingBoundary();
        _nativeTableFacts?.Invalidate();
        NativeFrame?.Validate();
        _state = State.Completing;

        try
        {
            Lease.ValidateNativeTransaction();
            Execution.Checkpoint(cancellationToken);

            if (Boundary.MarkerCreated)
            {
                using var call = MarkerDiagnostics()
                    .Observe(this, MySqlGraphNativeMarkerAction.Release);

                using var observation = ObserveMarker();
                await CurrentTransaction()
                    .ReleaseSavepointAsync(MarkerName, cancellationToken)
                    .ConfigureAwait(false);

                call.RequireCompleted();
                Boundary.MarkerReleased = true;
            }

            await VerifyCompletionActivityAsync(cancellationToken)
                .ConfigureAwait(false);

            await CloseAsync()
                .ConfigureAwait(false);

            Boundary.CompletionValidated = true;
            _state = State.Closed;
        }
        catch (Exception primary)
        {
            Boundary.RecordPrimary(primary);
            _state = State.CompletionFailed;

            throw;
        }
    }

    /// <summary>Attempts marker rollback, release, native evidence and close using only the cleanup token.</summary>
    /// <remarks>
    /// Every independent failure is retained in order; this helper neither annotates nor rethrows the primary.
    /// </remarks>
    internal async Task CompensateAsync(
        Exception primary,
        CancellationToken cleanupCancellationToken
    )
    {
        if (_state is State.Closed or State.Disposed)
        {
            throw new InvalidOperationException("The native mutation boundary has already finished.");
        }

        RejectPendingBoundary();
        Boundary.RecordPrimary(primary);
        _state = State.Compensating;
        _nativeTableFacts?.Invalidate();
        Boundary.FinalIdentityVerified = false;
        Boundary.FinalTransactionActive = null;

        if (Boundary is { MarkerCreated: true, MarkerReleased: false })
        {
            try
            {
                cleanupCancellationToken.ThrowIfCancellationRequested();
                using var call = MarkerDiagnostics()
                    .Observe(this, MySqlGraphNativeMarkerAction.Rollback);

                using var observation = ObserveMarker();
                await CurrentTransaction()
                    .RollbackToSavepointAsync(MarkerName, cleanupCancellationToken)
                    .ConfigureAwait(false);

                call.RequireCompleted();
                Boundary.MarkerRolledBack = true;
            }
            catch (Exception cleanup)
            {
                Boundary.RecordCleanup(cleanup);
            }

            try
            {
                cleanupCancellationToken.ThrowIfCancellationRequested();
                using var call = MarkerDiagnostics()
                    .Observe(this, MySqlGraphNativeMarkerAction.Release);

                using var observation = ObserveMarker();
                await CurrentTransaction()
                    .ReleaseSavepointAsync(MarkerName, cleanupCancellationToken)
                    .ConfigureAwait(false);

                call.RequireCompleted();
                Boundary.MarkerReleased = true;
            }
            catch (Exception cleanup)
            {
                Boundary.RecordCleanup(cleanup);
            }
        }

        var final = await MySqlGraphRuntimeFacts
            .TryReadCleanupTransactionStateAsync(
                Lease,
                Boundary,
                cleanupCancellationToken)
            .ConfigureAwait(false);

        if (final is { } observed)
        {
            try
            {
                Boundary.FinalTransactionActive = observed.Active;
                Lease.HostProofAuthority?.ObserveActivity(observed.Active);
                ValidateAddress(observed.Database);
                Boundary.FinalIdentityVerified = true;
            }
            catch (Exception cleanup)
            {
                Boundary.RecordCleanup(cleanup);
            }
        }

        try
        {
            await CloseAsync()
                .ConfigureAwait(false);
        }
        catch (Exception cleanup)
        {
            // WHY: A failed completion close is the same attempted Task, not an independent cleanup cause.
            if (!ReferenceEquals(primary, cleanup))
            {
                Boundary.RecordCleanup(cleanup);
            }
        }

        _state = State.Closed;
    }

    /// <summary>Tags only this existing frame's actual marker call; public events do not carry marker names.</summary>
    private MySqlGraphHostProofAuthority.MarkerObservation ObserveMarker() => NativeFrame?.ObserveMarker() ?? default;

    private MySqlGraphNativeMarkerDiagnostics MarkerDiagnostics() => Lease
                .Context.GetService<IDiagnosticsLogger<DbLoggerCategory.Database.Transaction>>()
            as MySqlGraphNativeMarkerDiagnostics
        ?? throw new InvalidOperationException("The actual native marker diagnostics are unavailable.");

    private async Task VerifyCompletionActivityAsync(
        CancellationToken cancellationToken
    )
    {
        var final = await MySqlGraphRuntimeFacts
            .ReadTransactionStateAsync(
                Lease,
                _execution,
                cancellationToken)
            .ConfigureAwait(false);

        Boundary.FinalTransactionActive = final.Active;
        Lease.HostProofAuthority?.ObserveActivity(final.Active);
        ValidateAddress(final.Database);
        Boundary.FinalIdentityVerified = true;

        if (Boundary.FinalTransactionActive is not true)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "The native host transaction ended before graph mutation completion.");
        }
    }

    private async Task CloseAsync()
    {
        try
        {
            await Lease
                .CloseOpenReferenceAsync()
                .ConfigureAwait(false);

            Boundary.CloseCompleted = true;
        }
        catch (Exception failure)
        {
            _closeFailure = failure;

            throw;
        }
    }
}
