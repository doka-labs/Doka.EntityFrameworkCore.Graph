namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Reports retained existing Host locks without granting new forward mutation permission.</summary>
internal enum MySqlGraphHostProtectionRollback
{
    /// <summary>The original protected Host epoch or complete compensation was not established.</summary>
    Unverified,

    /// <summary>The same native transaction retains the acquired existing owner and range locks.</summary>
    NativeLocksRetained,
}

/// <summary>Retains actual protected Host-domain observations inside one existing native frame.</summary>
/// <remarks>
/// Snapshot observations use ordinary EF reads. Current observations use native locking reads. Neither
/// proves completeness of earlier Host writers or grants permission to dispatch a Host save.
/// </remarks>
internal sealed partial class MySqlGraphHostDomainProtection : IDisposable
{
    // WHY: Every consumed subset carries its proof anchor, while a finite large Host
    // cohort cannot create an unbounded projection or parameter collection in one command.
    private const int MaximumSnapshotAddresses = 64;
    private readonly PreparedDomain[] _domains;
    private readonly MySqlGraphMutationScope _frame;
    private readonly long _reserved;
    private readonly DomainWitness[] _witnesses;
    private bool _disposed;
    private bool _invalidated;

    private MySqlGraphHostDomainProtection(
        MySqlGraphMutationScope frame,
        DomainWitness[] witnesses,
        PreparedDomain[] domains,
        long reserved
    )
    {
        _frame = frame;
        _witnesses = witnesses;
        _domains = domains;
        _reserved = reserved;
        Witnesses = Array.AsReadOnly(witnesses);
    }

    /// <summary>Gets finite observations whose lifetime ends with this handle or its original frame.</summary>
    internal IReadOnlyList<DomainWitness> Witnesses { get; }

    /// <summary>Releases client witnesses; transaction-owned native locks remain with the Host.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? failure = null;

        for (var index = _domains.Length - 1; index >= 0; index--)
        {
            failure = _domains[index]
                .ReleaseFeatures(failure);
        }

        foreach (var witness in _witnesses)
        {
            witness
                .Release();
        }

        Array.Clear(_witnesses);
        Array.Clear(_domains);
        failure = MySqlGraphMutationCleanup.Release(_frame.Boundary, _frame.Execution, _reserved, failure);
        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Holds actual missing selected-owner ranges without capturing a proof baseline or permission.</summary>
    internal static ValueTask<OwnerAbsence?> TryAcquireOwnerAbsenceAsync(
        MySqlGraphMutationScope frame,
        DomainRequest request,
        CancellationToken cancellationToken
    ) => OwnerAbsence.TryAcquireAsync(frame, request, cancellationToken);

    /// <summary>Protects actual declared ranges and captures distinct ordinary/current proof observations.</summary>
    internal static async ValueTask<MySqlGraphHostDomainProtection> AcquireAsync(
        MySqlGraphMutationScope frame,
        IReadOnlyList<DomainRequest> requests,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(requests);
        frame.Validate(cancellationToken);

        if (requests.Count == 0)
        {
            throw new ArgumentException(
                "Host protection requires a closed nonempty domain request set.",
                nameof(requests));
        }

        var bindings = new GraphBinding[requests.Count];
        long reserved = 1;
        var auxiliaryAddresses = false;

        for (var index = 0; index < requests.Count; index++)
        {
            var request = requests[index];
            ArgumentNullException.ThrowIfNull(request);
            request.Validate();
            bindings[index] = request.Binding;
            reserved = checked(reserved + 1 + request.Addresses.Count);

            // WHY: Check every requested source kind for auxiliary addressing before selecting the domain
            // acquisition path.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var address = 0; address < request.Addresses.Count; address++)
            {
                auxiliaryAddresses |= GraphSourceScope.IsAuxiliary(request.Addresses[address].Source.Kind);
            }
        }

        frame.BindHostDefinitions(bindings);
        frame.Execution.Retain(reserved);
        PreparedDomain[]? prepared = null;

        try
        {
            // WHY: All operands are frozen before the first native await. A caller cannot
            // change a domain or locator while locks for an earlier domain are being acquired.
            prepared = new PreparedDomain[requests.Count];

            for (var index = 0; index < requests.Count; index++)
            {
                prepared[index] = new PreparedDomain(requests[index]);
            }

            await RequireColumnsAsync(frame, prepared, cancellationToken)
                .ConfigureAwait(false);

            var witnesses = new DomainWitness[prepared.Length];

            for (var index = 0; index < prepared.Length; index++)
            {
                var domain = prepared[index];
                frame.RequireHostBinding(domain.Request.Binding);
                await MySqlGraphWriteProtection
                    .RequireRangeIsolationAsync(
                        frame,
                        domain.Request.Binding,
                        cancellationToken)
                    .ConfigureAwait(false);

                var version = await domain
                        .Version
                        .ReadCurrentAsync(frame, cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw Invariant("A current Host version owner is missing or has not been initialized.");

                var incarnation = ReferenceEquals(domain.Version, domain.Incarnation)
                    ? version
                    : await domain
                        .Incarnation
                        .ReadCurrentAsync(frame, cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw Invariant("A current Host incarnation owner is missing or has not been initialized.");

                await domain
                    .ProtectFeaturesAsync(frame, cancellationToken)
                    .ConfigureAwait(false);

                // WHY: AcquireAsync walks domain.Ranges in stored order, completing each native operation before
                // advancing.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var range = 0; range < domain.Ranges.Count; range++)
                {
                    await domain
                        .Ranges[range]
                        .DrainAsync(frame, cancellationToken, domain.Features)
                        .ConfigureAwait(false);
                }

                var baseline = auxiliaryAddresses
                    ? await domain
                        .ReadSnapshotAsync(frame, Array.Empty<SourceAddress>(), null, cancellationToken)
                        .ConfigureAwait(false)
                    : await domain
                        .ReadSnapshotAsync(frame, cancellationToken)
                        .ConfigureAwait(false);

                frame.Validate(cancellationToken);
                domain.Capture(version, incarnation, baseline);

                if (!auxiliaryAddresses)
                {
                    witnesses[index] = domain.Witness(frame, baseline);
                }
            }

            if (auxiliaryAddresses)
            {
                // WHY: A child and its parent can have different explicit proof owners. Capture
                // all original headers before computing addressed membership under their native domain union.
                for (var index = 0; index < prepared.Length; index++)
                {
                    var domain = prepared[index];
                    var anchors = await domain
                        .SelectAnchorsAsync(frame, prepared, cancellationToken)
                        .ConfigureAwait(false);

                    var baseline = await domain
                        .ReadSnapshotAsync(
                            frame,
                            domain.Request.Addresses,
                            domain.Header,
                            cancellationToken,
                            anchors)
                        .ConfigureAwait(false);

                    witnesses[index] = domain.Witness(frame, baseline);
                }
            }

            var protection = new MySqlGraphHostDomainProtection(frame, witnesses, prepared, reserved);

            return protection;
        }
        catch (Exception primary)
        {
            var failure = primary;

            if (prepared is not null)
            {
                for (var index = prepared.Length - 1; index >= 0; index--)
                {
                    // WHY: A failed PreparedDomain constructor leaves later slots null during reverse cleanup.
                    // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
                    failure = prepared[index]
                            ?.ReleaseFeatures(failure)
                        ?? failure;
                }
            }

            failure = MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, reserved, failure);
            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    /// <summary>Rejects expired handles and frames; validation supplies no independent writer-history proof.</summary>
    internal void Validate()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_invalidated)
        {
            throw new InvalidOperationException("The Host protection no longer admits forward observations.");
        }

        _frame.Validate(_frame.Execution.CancellationToken);

        foreach (var witness in _witnesses)
        {
            _frame.RequireHostBinding(witness.Request.Binding);
        }
    }

    /// <summary>Reads a finite subset under the captured ordinary header without minting another baseline.</summary>
    internal ValueTask<ParticipationPage> ObserveParticipationAsync(
        DomainWitness captured,
        IReadOnlyList<SourceAddress> addresses,
        CancellationToken cancellationToken
    ) => ParticipationPage.ReadAsync(this, captured, addresses, cancellationToken);

    /// <summary>Observes one authentic operation source under its complete original proof-header union.</summary>
    internal ValueTask<ParticipationPage> ObserveParticipationAsync(
        MySqlGraphNativeProofGuard.SourceRead read,
        IReadOnlyList<SourceAddress> addresses,
        CancellationToken cancellationToken
    ) => ParticipationPage.ReadAsync(this, read, addresses, cancellationToken);

    /// <summary>Observes finite canonical Host principals under their original captured proof union.</summary>
    internal ValueTask<ParticipationPage> ObserveCanonicalPrincipalAsync(
        MySqlGraphNativeProofGuard.CanonicalPrincipalProof proof,
        IReadOnlyList<SourceAddress> addresses,
        CancellationToken cancellationToken
    ) => ParticipationPage.ReadAsync(this, proof, addresses, cancellationToken);

    private void RequireCaptured(
        DomainWitness captured
    )
    {
        Validate();

        if (_witnesses.All(witness => !ReferenceEquals(witness, captured)))
        {
            throw new ArgumentException("The ordinary header belongs to another actual Host protection.");
        }
    }

    /// <summary>Consumes the runner's fresh native witness after actual marker compensation.</summary>
    internal ValueTask<MySqlGraphHostProtectionRollback> ReconcileRollbackAsync(
        MySqlGraphMutationScope frame,
        MySqlGraphMutationBoundary boundary,
        MySqlGraphMutationWitness witness,
        CancellationToken cleanupCancellationToken
    )
    {
        _invalidated = true;

        if (_disposed)
        {
            return ValueTask.FromResult(MySqlGraphHostProtectionRollback.Unverified);
        }

        foreach (var capturedWitness in _witnesses)
        {
            capturedWitness
                .Release();
        }

        return ReconcileOwnerLocksAsync(_frame, frame, boundary, witness, cleanupCancellationToken);
    }

    private static ValueTask<MySqlGraphHostProtectionRollback> ReconcileOwnerLocksAsync(
        MySqlGraphMutationScope original,
        MySqlGraphMutationScope frame,
        MySqlGraphMutationBoundary boundary,
        MySqlGraphMutationWitness witness,
        CancellationToken cleanupCancellationToken
    )
    {
        cleanupCancellationToken.ThrowIfCancellationRequested();

        if (!ReferenceEquals(frame, original)
            || !ReferenceEquals(boundary, original.Boundary)
            || !boundary.HasQualifiedRollbackMarker
            || !boundary.MarkerRolledBack
            || !boundary.MarkerReleased
            || boundary.GatesReleased
            || boundary.CleanupFailures.Count != 0)
        {
            return ValueTask.FromResult(MySqlGraphHostProtectionRollback.Unverified);
        }

        witness.RequireFor(original);

        // WHY: A genuine completed table read established the marker AFTER native participation.
        // Marker flags and an active SQL wrapper alone cannot prove an InnoDB prefix survived rollback.
        var retained = witness is { Active: true, AddressFailure: null };

        return ValueTask.FromResult(
            retained
                ? MySqlGraphHostProtectionRollback.NativeLocksRetained
                : MySqlGraphHostProtectionRollback.Unverified);
    }

    private static bool Covers(
        GraphHostReadProofDescriptor proof,
        GraphSourceDescriptor source
    ) => ReferenceEquals(proof.OwnerSource, source) || proof.SourcePaths.Contains(source.Path, StringComparer.Ordinal);

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    private static object? Snapshot(
        IProperty property,
        object? value
    ) => MySqlGraphHostProofStore.Snapshot(property, value);

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    /// <summary>Retains native selected-owner presence until the original frame ends or reconciles rollback.</summary>
    internal sealed class OwnerAbsence : IDisposable
    {
        private readonly MySqlGraphMutationScope _frame;
        private readonly OwnerPresence _presence;
        private readonly long _reserved;
        private bool _disposed;
        private bool _invalidated;

        private OwnerAbsence(
            MySqlGraphMutationScope frame,
            DomainRequest request,
            OwnerPresence presence,
            long reserved
        )
        {
            _frame = frame;
            Request = request;
            _presence = presence;
            _reserved = reserved;
        }

        /// <summary>Gets the exact original finite request, without issuing a proof-domain witness.</summary>
        internal DomainRequest Request { get; }

        /// <summary>Releases only client observation state; the Host continues owning native range locks.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            GraphReadCleanup.Throw(
                MySqlGraphMutationCleanup.Release(
                    _frame.Boundary,
                    _frame.Execution,
                    _reserved,
                    null));
        }

        /// <summary>Publishes a receipt only after real native owner reads and all independent cleanup.</summary>
        internal static async ValueTask<OwnerAbsence?> TryAcquireAsync(
            MySqlGraphMutationScope frame,
            DomainRequest request,
            CancellationToken cancellationToken
        )
        {
            ArgumentNullException.ThrowIfNull(frame);
            ArgumentNullException.ThrowIfNull(request);
            frame.Validate(cancellationToken);
            request.Validate();
            frame.RequireHostBinding(request.Binding);

            if (frame.Boundary.EffectsMayHaveDispatched)
            {
                throw Invariant("A missing-owner candidate must be closed before any possible Host effect.");
            }

            const long reserved = 3;
            frame.Execution.Retain(reserved);

            var release = true;

            try
            {
                await RequireColumnsAsync(frame, [new PreparedDomain(request)], cancellationToken, ownersOnly: true)
                    .ConfigureAwait(false);

                await MySqlGraphWriteProtection
                    .RequireRangeIsolationAsync(frame, request.Binding, cancellationToken)
                    .ConfigureAwait(false);

                await request
                    .Storage
                    .RequireOwnerDomainAsync(frame, cancellationToken)
                    .ConfigureAwait(false);

                var presence = await ReadPresenceAsync(frame, request.Storage, cancellationToken)
                    .ConfigureAwait(false);

                frame.Validate(cancellationToken);

                if (presence is { Version: true, Incarnation: true })
                {
                    return null;
                }

                // WHY: This handle describes only native owner-row absence. Even a present component
                // contributes no ordinary B header, token predecessor, journal entry or Host-save permit.
                var receipt = new OwnerAbsence(frame, request, presence, reserved);
                release = false;

                return receipt;
            }
            catch (Exception primary)
            {
                release = false;
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        frame.Boundary,
                        frame.Execution,
                        reserved,
                        primary));

                throw;
            }
            finally
            {
                if (release)
                {
                    GraphReadCleanup.Throw(
                        MySqlGraphMutationCleanup.Release(
                            frame.Boundary,
                            frame.Execution,
                            reserved,
                            null));
                }
            }
        }

        /// <summary>Requires the original held absence and presence vector after an excluded Host effect.</summary>
        internal async ValueTask RequireAbsentAsync(
            MySqlGraphMutationScope frame,
            CancellationToken cancellationToken
        )
        {
            Validate(frame, cancellationToken);
            await Request
                .Storage
                .RequireOwnerDomainAsync(frame, cancellationToken)
                .ConfigureAwait(false);

            var current = await ReadPresenceAsync(frame, Request.Storage, cancellationToken)
                .ConfigureAwait(false);

            Validate(frame, cancellationToken);

            if (current != _presence)
            {
                throw Invariant("A selected owner no longer has the original protected absence/presence shape.");
            }
        }

        private void Validate(
            MySqlGraphMutationScope frame,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_invalidated || !ReferenceEquals(frame, _frame))
            {
                throw new InvalidOperationException("The missing-owner candidate belongs to another native epoch.");
            }

            frame.Validate(cancellationToken);
            frame.RequireHostBinding(Request.Binding);
        }

        private static async ValueTask<OwnerPresence> ReadPresenceAsync(
            MySqlGraphMutationScope frame,
            MySqlGraphHostProofStore.Domain domain,
            CancellationToken cancellationToken
        )
        {
            var version = await domain
                .Version
                .ReadCurrentAsync(frame, cancellationToken)
                .ConfigureAwait(false);

            var incarnation = ReferenceEquals(domain.Version, domain.Incarnation)
                ? version
                : await domain
                    .Incarnation
                    .ReadCurrentAsync(frame, cancellationToken)
                    .ConfigureAwait(false);

            return new OwnerPresence(version is not null, incarnation is not null);
        }

        /// <summary>Invalidates forward use and consumes the same runner-owned native rollback witness.</summary>
        internal ValueTask<MySqlGraphHostProtectionRollback> ReconcileRollbackAsync(
            MySqlGraphMutationScope frame,
            MySqlGraphMutationBoundary boundary,
            MySqlGraphMutationWitness witness,
            CancellationToken cleanupCancellationToken
        )
        {
            _invalidated = true;

            if (_disposed)
            {
                return ValueTask.FromResult(MySqlGraphHostProtectionRollback.Unverified);
            }

            return ReconcileOwnerLocksAsync(_frame, frame, boundary, witness, cleanupCancellationToken);
        }

        private readonly record struct OwnerPresence(
            bool Version,
            bool Incarnation
        );
    }
}
