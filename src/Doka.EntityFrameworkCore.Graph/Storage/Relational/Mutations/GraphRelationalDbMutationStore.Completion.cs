namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationStore
{
    public override async ValueTask CompleteAsync(
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_boundary.MarkerCreated
            && _dialect.ReleaseSql(Marker) is { } release)
        {
            await CommandAsync(release, cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: SQL Server retains savepoints until Host completion; it has no RELEASE statement.
        // Completion means every native action required by this engine's marker contract succeeded.
        _boundary.MarkerReleased = true;
        await _owner
            .DropDatabaseImagesAsync(cancellationToken)
            .ConfigureAwait(false);

        await _dialect
            .RequireTransactionAsync(Lease, cancellationToken)
            .ConfigureAwait(false);

        await Lease
            .CloseOpenReferenceAsync()
            .ConfigureAwait(false);

        _boundary.CloseCompleted = true;
        _boundary.CompletionValidated = true;
    }

    public override async ValueTask CompensateAsync(
        Exception primary,
        CancellationToken cleanupCancellationToken
    )
    {
        _boundary.RecordPrimary(primary);

        if (_boundary is { HasQualifiedRollbackMarker: true, MarkerReleased: false })
        {
            try
            {
                await CleanupCommandAsync(_dialect.RollbackSql(Marker), cleanupCancellationToken)
                    .ConfigureAwait(false);

                _boundary.MarkerRolledBack = true;
            }
            catch (Exception cleanup)
            {
                _boundary.RecordCleanup(cleanup);
            }

            try
            {
                if (_dialect.ReleaseSql(Marker) is { } release)
                {
                    await CleanupCommandAsync(release, cleanupCancellationToken)
                        .ConfigureAwait(false);
                }

                _boundary.MarkerReleased = true;
            }
            catch (Exception cleanup)
            {
                _boundary.RecordCleanup(cleanup);
            }
        }

        try
        {
            await Lease
                .CloseOpenReferenceAsync()
                .ConfigureAwait(false);

            _boundary.CloseCompleted = true;
        }
        catch (Exception cleanup)
        {
            if (!ReferenceEquals(primary, cleanup))
            {
                _boundary.RecordCleanup(cleanup);
            }
        }
    }

    public override async ValueTask<GraphRelationalMutationStoreWitness?> CaptureWitnessAsync(
        CancellationToken cleanupCancellationToken
    )
    {
        try
        {
            Lease.ValidateWitness(cleanupCancellationToken);
            var active = await _dialect
                .IsTransactionActiveAsync(Lease, cleanupCancellationToken)
                .ConfigureAwait(false);

            Exception? addressFailure = null;

            try
            {
                Binding.ValidateReferenceAddress();
            }
            catch (Exception failure)
            {
                addressFailure = failure;
            }

            return new Witness(active, addressFailure);
        }
        catch (Exception failure)
        {
            _boundary.RecordCleanup(failure);

            try
            {
                await _owner
                    .DropDatabaseImagesAsync(cleanupCancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                _boundary.RecordCleanup(cleanup);
            }

            // WHY: A failed probe does not establish native activity or whole-Host rollback.
            return null;
        }
    }

    internal override async ValueTask<GraphRelationalMutationReconciliation> ReconcileAsync(
        GraphRelationalMutationStoreWitness witness,
        CancellationToken cleanupCancellationToken
    )
    {
        try
        {
            if (!witness.Active
                || witness.AddressFailure is not null
                || !_protected)
            {
                return GraphRelationalMutationReconciliation.Unverified;
            }

            if (!_boundary.EffectsMayHaveDispatched)
            {
                return GraphRelationalMutationReconciliation.NoTouchedState;
            }

            if (!_boundary.MarkerRolledBack
                || !_boundary.MarkerReleased
                || !_dialect.ProtectionSurvivesSavepointRollback
                || (UnverifiedDispatch && _owner is not { _databaseImageMode: true, _databaseImagesReady: true })
                || _owner._hostDispatchUnverified)
            {
                return GraphRelationalMutationReconciliation.Unverified;
            }

            if (_owner._databaseImageMode)
            {
                return _owner._databaseImagesReady
                    && await _owner
                        .VerifyDatabaseImagesAsync(cleanupCancellationToken)
                        .ConfigureAwait(false)
                        ? GraphRelationalMutationReconciliation.ProtectedPrefixRestored
                        : GraphRelationalMutationReconciliation.Unverified;
            }

            for (var index = _before.Count - 1; index >= 0; index--)
            {
                var image = _before[index];

                if (!await _dialect
                        .ProtectReconciledRowAsync(
                            Lease,
                            image.Source,
                            image.Locator,
                            image.Values is not null,
                            cleanupCancellationToken)
                        .ConfigureAwait(false)
                    || !await VerifyBeforeAsync(image, cleanupCancellationToken)
                        .ConfigureAwait(false))
                {
                    return GraphRelationalMutationReconciliation.Unverified;
                }
            }

            return GraphRelationalMutationReconciliation.ProtectedPrefixRestored;
        }
        finally
        {
            // WHY: The final native witness runs before gates are released. Private image cleanup
            // belongs before that witness, including failed capture and unknown dispatch paths.
            await _owner
                .DropDatabaseImagesAsync(cleanupCancellationToken)
                .ConfigureAwait(false);
        }
    }

    private sealed class Witness : GraphRelationalMutationStoreWitness
    {
        public Witness(
            bool active,
            Exception? addressFailure
        )
        {
            Active = active;
            AddressFailure = addressFailure;
        }

        public override bool Active { get; }
        public override Exception? AddressFailure { get; }
    }
}
