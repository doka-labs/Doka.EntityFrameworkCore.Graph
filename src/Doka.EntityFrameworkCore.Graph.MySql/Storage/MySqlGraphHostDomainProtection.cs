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

        if (!_witnesses.Any(witness => ReferenceEquals(witness, captured)))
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

    private static object? Snapshot(
        IProperty property,
        object? value
    ) => MySqlGraphHostProofStore.Snapshot(property, value);

    private static async ValueTask RequireColumnsAsync(
        MySqlGraphMutationScope frame,
        IReadOnlyList<PreparedDomain> domains,
        CancellationToken cancellationToken,
        bool ownersOnly = false
    )
    {
        var addresses = new List<MySqlGraphNativeColumnFacts.Address>();
        var positions = new Dictionary<MySqlGraphNativeColumnFacts.Address, int>();
        var requirements = new List<(int Position, IProperty Property, GraphNativePropertyFacts Facts)>();
        var selected = new HashSet<(IProperty Property, GraphNativePropertyFacts Facts)>();
        var proofs = new HashSet<GraphHostReadProofDescriptor>(ReferenceEqualityComparer.Instance);

        // WHY: RequireColumnsAsync checks domains in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < domains.Count; index++)
        {
            var domain = domains[index];

            if (!proofs.Add(domain.Request.Proof))
            {
                continue;
            }

            AddOwner(domain.Version);
            AddOwner(domain.Incarnation);

            if (ownersOnly)
            {
                continue;
            }

            // WHY: Collect range columns in proof declaration order before checking their native inventory.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var range = 0; range < domain.Ranges.Count; range++)
            {
                AddRange(domain.Ranges[range]);
            }

            for (var sourceIndex = 0; sourceIndex < domain.Request.Proof.SourcePaths.Count; sourceIndex++)
            {
                var source = domain.Request.Binding.Descriptor.Sources.Single(source =>
                    source.Path == domain.Request.Proof.SourcePaths[sourceIndex]);

                AddSource(source, domain.Ranges[sourceIndex]);

                if (GraphSourceScope.IsAuxiliary(source.Kind))
                {
                    var chain = GraphSourceScope.Resolve(domain.Request.Binding.Descriptor, source);

                    for (var level = 1; level < chain.Count; level++)
                    {
                        AddSource(
                            chain[level],
                            MySqlGraphHostProofStore.Range.ForSource(
                                domain.Request.Storage,
                                chain[level]));
                    }
                }
            }

            for (var dependency = 0; dependency < domain.Request.Proof.Dependencies.Count; dependency++)
            {
                var declaration = domain.Request.Proof.Dependencies[dependency];
                var range = domain.Ranges[domain.Request.Proof.SourcePaths.Count + dependency];

                // WHY: Include declared enum and set write properties in this proof domain's native column
                // requirements.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var property = 0; property < declaration.WriteProperties.Count; property++)
                {
                    var selectedProperty = declaration.WriteProperties[property].Metadata;

                    if (MySqlGraphIdentityFacts.ScalarTypeNameBase(selectedProperty.GetRelationalTypeMapping())
                        is "enum" or "set")
                    {
                        Add(range, selectedProperty);
                    }
                }
            }

            void AddOwner(
                MySqlGraphHostProofStore.Component owner
            )
            {
                AddRange(owner.Range);
                Add(owner.Range, owner.Property);
            }

            void AddSource(
                GraphSourceDescriptor source,
                MySqlGraphHostProofStore.Range range
            )
            {
                AddRange(range);

                foreach (var property in GraphModelFactSelection.ImplicitPresenceProperties(source.Metadata))
                {
                    Add(range, (IProperty)property);
                }

                foreach (var key in new[] { source.GraphKey, source.Key, source.SourceKey, source.TargetKey }
                    .Concat(source.Roles.Select(role => role.KeyBinding))
                    .OfType<GraphKeyDescriptor>())
                {
                    foreach (var property in key.Properties.Concat(key.DependentForeignKey))
                    {
                        if (source
                            .Metadata
                            .GetProperties()
                            .Contains(property.Metadata))
                        {
                            Add(range, property.Metadata);
                        }
                    }
                }
            }

            void AddRange(
                MySqlGraphHostProofStore.Range range
            )
            {
                // WHY: Add captured scope properties to native requirements before the physical locator properties.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var propertyIndex = 0; propertyIndex < range.ScopeProperties.Count; propertyIndex++)
                {
                    var property = range.ScopeProperties[propertyIndex];

                    Add(range, property);
                }

                // WHY: Add physical locator columns in their declared key order to this range's requirements.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var locator = 0; locator < range.Locator.Count; locator++)
                {
                    Add(range, range.Locator[locator]);
                }
            }

            void Add(
                MySqlGraphHostProofStore.Range range,
                IProperty property
            )
            {
                var store = range.Table.Store;
                var column = property.GetColumnName(store);
                var facts = domain.Request.Binding.Descriptor.NativeFacts?.Properties.SingleOrDefault(fact =>
                        fact.EntityName == property.DeclaringType.Name
                        && fact.PropertyName == property.Name
                        && fact.TableName == store.Name
                        && fact.Schema == store.Schema
                        && fact.ColumnName == column)
                    ?? throw Invariant("A consumed Host column has no captured native declaration.");

                if (!selected.Add((property, facts)))
                {
                    return;
                }

                var address = new MySqlGraphNativeColumnFacts.Address(
                    store.Schema,
                    store.Name,
                    column ?? throw Invariant("A consumed Host column lost its actual physical address."));

                if (!positions.TryGetValue(address, out var position))
                {
                    position = addresses.Count;
                    positions.Add(address, position);
                    addresses.Add(address);
                }

                requirements.Add((position, property, facts));
            }
        }

        var actual = await MySqlGraphNativeColumnFacts
            .ReadAsync(
                frame,
                addresses,
                cancellationToken)
            .ConfigureAwait(false);

        // WHY: RequireColumnsAsync checks requirements in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < requirements.Count; index++)
        {
            var requirement = requirements[index];

            if (!MySqlGraphNativeColumnFacts.MatchesDeclaredColumn(
                actual[requirement.Position],
                requirement.Property,
                requirement.Facts))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "A consumed Host or private-family column differs from its own declared native representation.");
            }
        }

        frame.Validate(cancellationToken);
    }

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

    /// <summary>Owns finite ordered membership under the exact captured header and original protection.</summary>
    internal sealed class ParticipationPage : IDisposable
    {
        private readonly MySqlGraphNativeProofGuard.CanonicalPrincipalProof? _canonical;
        private readonly DomainWitness _captured;
        private readonly MySqlGraphHostDomainProtection _owner;
        private readonly long _reserved;
        private readonly DomainWitness[]? _union;
        private readonly bool[] _values;
        private bool _disposed;

        private ParticipationPage(
            MySqlGraphHostDomainProtection owner,
            DomainWitness captured,
            bool[] values,
            long reserved,
            DomainWitness[]? union = null,
            MySqlGraphNativeProofGuard.CanonicalPrincipalProof? canonical = null
        )
        {
            _owner = owner;
            _captured = captured;
            _union = union;
            _canonical = canonical;
            _values = values;
            _reserved = reserved;
        }

        /// <summary>Gets the finite input count without exposing or changing the captured addresses.</summary>
        internal int Count
        {
            get
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                return _values.Length;
            }
        }

        /// <summary>Releases page accounting without releasing Host locks or its captured header.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Array.Clear(_values);

            if (_union is not null)
            {
                Array.Clear(_union);
            }

            var failure = MySqlGraphMutationCleanup.Release(
                _owner._frame.Boundary,
                _owner._frame.Execution,
                _reserved,
                null);

            GraphReadCleanup.Throw(failure);
        }

        /// <summary>Performs the actual anchored read before constructing its private result.</summary>
        internal static ValueTask<ParticipationPage> ReadAsync(
            MySqlGraphHostDomainProtection owner,
            DomainWitness captured,
            IReadOnlyList<SourceAddress> addresses,
            CancellationToken cancellationToken
        ) => ReadCoreAsync(owner, captured, null, addresses, cancellationToken);

        /// <summary>Borrows the actual source-read owner's native-selected original proof union.</summary>
        internal static ValueTask<ParticipationPage> ReadAsync(
            MySqlGraphHostDomainProtection owner,
            MySqlGraphNativeProofGuard.SourceRead read,
            IReadOnlyList<SourceAddress> addresses,
            CancellationToken cancellationToken
        )
        {
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(read);
            read.ValidateCurrent(owner._frame, read.Source);

            if (read.Observations.Count == 0)
            {
                throw Invariant("An authentic source read requires its closed ordinary header union.");
            }

            return ReadCoreAsync(owner, read.Observations[0].Baseline, read, addresses, cancellationToken);
        }

        /// <summary>Uses the real finite page producer for a closed canonical Host-principal purpose.</summary>
        internal static ValueTask<ParticipationPage> ReadAsync(
            MySqlGraphHostDomainProtection owner,
            MySqlGraphNativeProofGuard.CanonicalPrincipalProof proof,
            IReadOnlyList<SourceAddress> addresses,
            CancellationToken cancellationToken
        )
        {
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(proof);
            proof.ValidateCurrent(owner._frame, proof.Source);

            if (proof.Observations.Count == 0)
            {
                throw Invariant("A canonical Host-principal read requires its original captured header union.");
            }

            return ReadCoreAsync(
                owner,
                proof.Observations[0].Baseline,
                proof.Headers,
                addresses,
                cancellationToken,
                proof);
        }

        private static async ValueTask<ParticipationPage> ReadCoreAsync(
            MySqlGraphHostDomainProtection owner,
            DomainWitness captured,
            MySqlGraphNativeProofGuard.SourceRead? read,
            IReadOnlyList<SourceAddress> addresses,
            CancellationToken cancellationToken,
            MySqlGraphNativeProofGuard.CanonicalPrincipalProof? canonical = null
        )
        {
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(captured);
            ArgumentNullException.ThrowIfNull(addresses);
            owner.RequireCaptured(captured);
            canonical?.ValidateCurrent(owner._frame, canonical.Source);
            var reserved = checked(1L
                + addresses.Count
                + (canonical?.Observations.Count ?? read?.Observations.Count ?? 0));

            owner._frame.Execution.Retain(reserved);
            ParticipationPage? result = null;
            Exception? failure = null;

            try
            {
                DomainWitness[]? union = null;
                SnapshotAnchor[]? anchors = null;
                var request = captured.Request;

                if (read is not null)
                {
                    var observations = canonical?.Observations ?? read.Observations;
                    union = new DomainWitness[observations.Count];
                    anchors = new SnapshotAnchor[union.Length];
                    var distinct = new HashSet<DomainWitness>(ReferenceEqualityComparer.Instance);

                    for (var index = 0; index < union.Length; index++)
                    {
                        var baseline = observations[index].Baseline;
                        owner.RequireCaptured(baseline);

                        if (!ReferenceEquals(baseline.Request.Binding, read.Binding)
                            || !distinct.Add(baseline))
                        {
                            throw Invariant("A source read substituted or duplicated its original header binding.");
                        }

                        union[index] = baseline;
                        anchors[index] = new SnapshotAnchor(
                            new PreparedDomain(baseline.Request, read.GraphOperand),
                            new SnapshotHeader(baseline.SnapshotVersion, baseline.SnapshotIncarnation));
                    }

                    var chain = GraphSourceScope.Resolve(read.Binding.Descriptor, read.Source);

                    // WHY: ReadCoreAsync checks chain in stored order and stops at the first invalid coordinate.
                    // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                    for (var level = 0; level < chain.Count; level++)
                    {
                        if (!union.Any(baseline => Covers(baseline.Request.Proof, chain[level])))
                        {
                            throw Invariant("An auxiliary source cannot inherit its parent's explicit proof coverage.");
                        }
                    }
                }

                var selected = new SourceAddress[addresses.Count];

                for (var index = 0; index < selected.Length; index++)
                {
                    var address = addresses[index];
                    ArgumentNullException.ThrowIfNull(address);
                    var covered = union is null
                        ? Covers(request.Proof, address.Source)
                        : union.Any(baseline => Covers(baseline.Request.Proof, address.Source));

                    if (!request.Binding.Descriptor.Sources.Any(source => ReferenceEquals(source, address.Source))
                        || !covered
                        || (read is not null && !ReferenceEquals(read.Source, address.Source)))
                    {
                        throw new ArgumentException("A participation subset cannot widen its actual source closure.");
                    }

                    var locator = MySqlGraphSourceQuery.Locator(address.Source);

                    if (locator.Count != address.Locator.Count
                        || !locator.SequenceEqual(address.Locator, ReferenceEqualityComparer.Instance))
                    {
                        throw new ArgumentException("A participation address changed its complete physical locator.");
                    }

                    selected[index] = address;

                    if (canonical is not null
                        && (address.NativeInputs is null
                            || !ReferenceEquals(address.Source, canonical.Source)))
                    {
                        throw Invariant("A canonical Host-principal address requires its genuine native source row.");
                    }
                }

                var header = new SnapshotHeader(captured.SnapshotVersion, captured.SnapshotIncarnation);
                var domain = anchors is null
                    ? new PreparedDomain(request)
                    : anchors[0].Domain;

                var observed = await domain
                    .ReadSnapshotAsync(
                        owner._frame,
                        selected,
                        header,
                        cancellationToken,
                        anchors,
                        canonical)
                    .ConfigureAwait(false);

                owner.RequireCaptured(captured);
                read?.ValidateCurrent(owner._frame, read.Source);
                canonical?.ValidateCurrent(owner._frame, canonical.Source);
                var values = new bool[selected.Length];

                for (var index = 0; index < values.Length; index++)
                {
                    values[index] = observed[index + 3] is true;
                }

                result = new ParticipationPage(owner, captured, values, reserved, union, canonical);
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            if (result is null)
            {
                failure = MySqlGraphMutationCleanup.Release(
                    owner._frame.Boundary,
                    owner._frame.Execution,
                    reserved,
                    failure);
            }

            GraphReadCleanup.Throw(failure);

            return result ?? throw Invariant("The captured participation page was not produced.");
        }

        /// <summary>Gets the ordinary membership at the corresponding original input position.</summary>
        internal bool Participates(
            int index
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _owner.RequireCaptured(_captured);
            _canonical?.ValidateCurrent(_owner._frame, _canonical.Source);

            if (_union is not null)
            {
                foreach (var headerItem in _union)
                {
                    _owner.RequireCaptured(headerItem);
                }
            }

            return _values[index];
        }
    }

    private readonly record struct SnapshotHeader(
        object? Version,
        object? Incarnation
    );

    private readonly record struct SnapshotAnchor(
        PreparedDomain Domain,
        SnapshotHeader Header
    );

    /// <summary>Identifies an actual declared domain and the finite participation addresses being consumed.</summary>
    internal sealed class DomainRequest
    {
        internal DomainRequest(
            GraphBinding binding,
            GraphHostReadProofDescriptor proof,
            object domainKey,
            IReadOnlyList<SourceAddress> addresses
        )
        {
            ArgumentNullException.ThrowIfNull(binding);
            ArgumentNullException.ThrowIfNull(proof);
            ArgumentNullException.ThrowIfNull(domainKey);
            ArgumentNullException.ThrowIfNull(addresses);
            Storage = MySqlGraphHostProofStore.Bind(binding, proof, domainKey);
            Addresses = Array.AsReadOnly(addresses.ToArray());
            Validate();
        }

        internal MySqlGraphHostProofStore.Domain Storage { get; }
        internal GraphBinding Binding => Storage.Binding;
        internal GraphHostReadProofDescriptor Proof => Storage.Proof;
        internal object DomainKey => Storage.DomainKey;
        internal IReadOnlyList<SourceAddress> Addresses { get; }

        internal void Validate()
        {
            Binding.ValidateReferenceAddress();

            if (!Binding.Descriptor.HostReadProofs.Any(proof => ReferenceEquals(proof, Proof))
                || !Proof.DomainKeyType.IsInstanceOfType(DomainKey)
                || Proof.DomainKeyType != Binding.Descriptor.GraphKeyType)
            {
                throw new ArgumentException("The Host domain must use its actual definition, proof and typed key.");
            }

            // WHY: Validate checks Addresses in stored order and stops at the first invalid coordinate.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < Addresses.Count; index++)
            {
                var address = Addresses[index];
                ArgumentNullException.ThrowIfNull(address);

                if (!Binding.Descriptor.Sources.Any(source => ReferenceEquals(source, address.Source))
                    || !Proof.SourcePaths.Contains(address.Source.Path, StringComparer.Ordinal))
                {
                    throw new ArgumentException("A consumed address is outside this proof's declared source coverage.");
                }
            }
        }
    }

    /// <summary>Snapshots a complete actual physical locator without inventing a graph-key identity.</summary>
    internal sealed class SourceAddress
    {
        private readonly object?[]? _values;

        internal SourceAddress(
            GraphSourceDescriptor source,
            IReadOnlyList<object?> values
        )
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(values);
            Source = source;
            Locator = MySqlGraphSourceQuery.Locator(source);

            if (values.Count != Locator.Count)
            {
                throw new ArgumentException(
                    "A consumed source address must contain every physical locator coordinate.");
            }

            var captured = new object?[values.Count];

            for (var index = 0; index < captured.Length; index++)
            {
                captured[index] = Snapshot(Locator[index], values[index]);
            }

            _values = captured;
        }

        private SourceAddress(
            GraphSourceDescriptor source,
            MySqlGraphNativeReadDependency.RowInputs inputs
        )
        {
            Source = source;
            Locator = MySqlGraphSourceQuery.Locator(source);
            NativeInputs = inputs;

            if (inputs.Count != Locator.Count)
            {
                throw Invariant("A genuine source address lost its complete native primary key.");
            }
        }

        internal GraphSourceDescriptor Source { get; }
        internal IReadOnlyList<IProperty> Locator { get; }
        internal MySqlGraphNativeReadDependency.RowInputs? NativeInputs { get; }

        internal IReadOnlyList<object?> Values
        {
            get
            {
                var captured = _values
                    ?? throw Invariant("A native source address does not grant decoded locator values.");

                var copy = new object?[captured.Length];

                for (var index = 0; index < copy.Length; index++)
                {
                    copy[index] = Snapshot(Locator[index], captured[index]);
                }

                return Array.AsReadOnly(copy);
            }
        }

        /// <summary>Borrows every native PK coordinate from this exact genuine source row and binding.</summary>
        internal static SourceAddress FromNative(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphOrdinarySourceRead.Page page,
            int row
        ) => new(page.Source, MySqlGraphNativeReadDependency.ObserveSourceRow(frame, binding, page, row));

        /// <summary>Intersects the ordinary EF population with its complete borrowed native PK point.</summary>
        internal IQueryable NativeRoot(
            GraphBinding binding,
            IQueryable ordinary
        )
        {
            var inputs = NativeInputs ?? throw Invariant("The source address has no genuine native input owner.");
            var uses = Locator
                .Select((property, index) => (index, property))
                .ToArray();

            return MySqlGraphSourceQuery.NativeInputRoot(inputs.Frame, binding, Source, ordinary, inputs, uses);
        }
    }

    /// <summary>Retains separate B/C proof values and participation consumed in the ordinary B statement.</summary>
    internal sealed class DomainWitness
    {
        private readonly object? _currentIncarnation;
        private readonly object? _currentVersion;
        private readonly MySqlGraphMutationScope _frame;
        private readonly IProperty _incarnationProperty;
        private readonly object? _snapshotIncarnation;
        private readonly IReadOnlyList<bool> _snapshotParticipation;
        private readonly object? _snapshotVersion;
        private readonly IProperty _versionProperty;
        private bool _released;

        internal DomainWitness(
            MySqlGraphMutationScope frame,
            DomainRequest request,
            IProperty versionProperty,
            IProperty incarnationProperty,
            object?[] baseline,
            MySqlGraphHostProofStore.CurrentComponent version,
            MySqlGraphHostProofStore.CurrentComponent incarnation
        )
        {
            _frame = frame;
            Request = request;
            _versionProperty = versionProperty;
            _incarnationProperty = incarnationProperty;
            _snapshotVersion = Snapshot(versionProperty, baseline[0]);
            _snapshotIncarnation = Snapshot(incarnationProperty, baseline[1]);
            _currentVersion = Snapshot(versionProperty, version.Value);
            _currentIncarnation = Snapshot(incarnationProperty, incarnation.Value);
            CurrentVersionOwner = version.Owner;
            CurrentIncarnationOwner = incarnation.Owner;
            var participation = new bool[request.Addresses.Count];

            for (var index = 0; index < participation.Length; index++)
            {
                participation[index] = baseline[index + 3] is true;
            }

            _snapshotParticipation = Array.AsReadOnly(participation);
        }

        internal DomainRequest Request { get; }
        internal MySqlGraphHostProofStore.OwnerAddress CurrentVersionOwner { get; }
        internal MySqlGraphHostProofStore.OwnerAddress CurrentIncarnationOwner { get; }
        internal object? SnapshotVersion => Read(_versionProperty, _snapshotVersion);
        internal object? SnapshotIncarnation => Read(_incarnationProperty, _snapshotIncarnation);
        internal object? CurrentVersion => Read(_versionProperty, _currentVersion);
        internal object? CurrentIncarnation => Read(_incarnationProperty, _currentIncarnation);

        internal IReadOnlyList<bool> SnapshotParticipation
        {
            get
            {
                Validate();

                return _snapshotParticipation;
            }
        }

        internal void Release() => _released = true;

        private object? Read(
            IProperty property,
            object? value
        )
        {
            Validate();

            return Snapshot(property, value);
        }

        private void Validate()
        {
            ObjectDisposedException.ThrowIf(_released, this);
            _frame.Validate(_frame.Execution.CancellationToken);
        }
    }

    private sealed class PreparedDomain
    {
        private readonly object _graphOperand;
        private SnapshotHeader? _header;
        private MySqlGraphHostProofStore.CurrentComponent? _incarnation;
        private MySqlGraphHostProofStore.CurrentComponent? _version;

        internal PreparedDomain(
            DomainRequest request,
            object? graphOperand = null
        )
        {
            Request = request;
            _graphOperand = MySqlGraphHostProofStore.CaptureDomain(
                request.Binding,
                request.Proof,
                graphOperand ?? request.DomainKey);
        }

        internal DomainRequest Request { get; }
        internal MySqlGraphHostProofStore.Component Version => Request.Storage.Version;
        internal MySqlGraphHostProofStore.Component Incarnation => Request.Storage.Incarnation;
        internal IReadOnlyList<MySqlGraphHostProofStore.Range> Ranges => Request.Storage.Ranges;
        internal MySqlGraphFeatureProtection.Protection? Features { get; private set; }
        internal SnapshotHeader Header => _header ?? throw Invariant("The original ordinary header is absent.");

        private object GraphOperand => MySqlGraphHostProofStore.CaptureDomain(
            Request.Binding,
            Request.Proof,
            _graphOperand);

        internal async ValueTask ProtectFeaturesAsync(
            MySqlGraphMutationScope frame,
            CancellationToken cancellationToken
        ) => Features = await Request
            .Storage
            .ProtectFeaturesAsync(frame, cancellationToken)
            .ConfigureAwait(false);

        internal Exception? ReleaseFeatures(
            Exception? failure
        )
        {
            var features = Features;
            Features = null;

            return features?.Release(failure) ?? failure;
        }

        internal void Capture(
            MySqlGraphHostProofStore.CurrentComponent version,
            MySqlGraphHostProofStore.CurrentComponent incarnation,
            object?[] baseline
        )
        {
            _version = version;
            _incarnation = incarnation;
            _header = new SnapshotHeader(
                Snapshot(Version.Property, baseline[0]),
                Snapshot(Incarnation.Property, baseline[1]));
        }

        internal DomainWitness Witness(
            MySqlGraphMutationScope frame,
            object?[] baseline
        ) => new(
            frame,
            Request,
            Version.Property,
            Incarnation.Property,
            baseline,
            _version ?? throw Invariant("The protected current version is absent."),
            _incarnation ?? throw Invariant("The protected current incarnation is absent."));

        internal async ValueTask<IReadOnlyList<SnapshotAnchor>> SelectAnchorsAsync(
            MySqlGraphMutationScope frame,
            IReadOnlyList<PreparedDomain> domains,
            CancellationToken cancellationToken
        )
        {
            var required = new HashSet<GraphSourceDescriptor>(ReferenceEqualityComparer.Instance);

            // WHY: SelectAnchorsAsync appends Request.Addresses entries directly in their existing traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < Request.Addresses.Count; index++)
            {
                var chain = GraphSourceScope.Resolve(Request.Binding.Descriptor, Request.Addresses[index].Source);

                // WHY: SelectAnchorsAsync appends chain entries directly in their existing traversal order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var level = 0; level < chain.Count; level++)
                {
                    required.Add(chain[level]);
                    AddPrincipal(chain[level].SourceKey);
                    AddPrincipal(chain[level].TargetKey);
                }
            }

            var selected = new List<SnapshotAnchor>();

            // WHY: SelectAnchorsAsync walks domains in stored order, completing each native operation before
            // advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < domains.Count; index++)
            {
                var domain = domains[index];

                if (!ReferenceEquals(Request.Binding, domain.Request.Binding)
                    || (required.Count != 0 && !required.Any(source => Covers(domain.Request.Proof, source)))
                    || (required.Count == 0 && !ReferenceEquals(this, domain)))
                {
                    continue;
                }

                if (ReferenceEquals(this, domain)
                    || await Request
                        .Storage
                        .SameGraphAsync(frame, domain.Request.Storage, cancellationToken)
                        .ConfigureAwait(false))
                {
                    selected.Add(new SnapshotAnchor(domain, domain.Header));
                }
            }

            // WHY: Check every required source against the selected closed proof anchors before returning them.
            // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
            foreach (var source in required)
            {
                if (!selected.Any(anchor => Covers(anchor.Domain.Request.Proof, source)))
                {
                    throw Invariant("An ordinary owner source lacks its explicitly closed graph-domain header.");
                }
            }

            return selected.AsReadOnly();

            void AddPrincipal(
                GraphKeyDescriptor? key
            )
            {
                if (key?.PrincipalSourcePath is { } path)
                {
                    required.Add(Request.Binding.Descriptor.Sources.Single(source => source.Path == path));
                }
            }
        }

        internal ValueTask<object?[]> ReadSnapshotAsync(
            MySqlGraphMutationScope frame,
            CancellationToken cancellationToken
        ) => ReadSnapshotAsync(frame, Request.Addresses, null, cancellationToken);

        internal async ValueTask<object?[]> ReadSnapshotAsync(
            MySqlGraphMutationScope frame,
            IReadOnlyList<SourceAddress> addresses,
            SnapshotHeader? capturedHeader,
            CancellationToken cancellationToken,
            IReadOnlyList<SnapshotAnchor>? anchors = null,
            MySqlGraphNativeProofGuard.CanonicalPrincipalProof? canonical = null
        )
        {
            var baseline = new object?[checked(3 + addresses.Count)];
            var header = capturedHeader;

            if (addresses.Any(address => GraphSourceScope.IsAuxiliary(address.Source.Kind)))
            {
                var observed = await ReadSnapshotAsync(
                        frame,
                        Array.Empty<SourceAddress>(),
                        header,
                        cancellationToken,
                        anchors)
                    .ConfigureAwait(false);

                baseline[0] = Snapshot(Version.Property, observed[0]);
                baseline[1] = Snapshot(Incarnation.Property, observed[1]);
                baseline[2] = true;
                header = new SnapshotHeader(baseline[0], baseline[1]);

                for (var index = 0; index < addresses.Count; index++)
                {
                    var address = addresses[index];
                    var chain = GraphSourceScope.Resolve(Request.Binding.Descriptor, address.Source);
                    baseline[index + 3] = await ReadParticipationAsync(
                            frame,
                            chain,
                            0,
                            () => AddressRoot(address, anchors),
                            true,
                            header.Value,
                            anchors,
                            cancellationToken,
                            address.NativeInputs)
                        .ConfigureAwait(false);
                }

                return baseline;
            }

            for (var offset = 0;; offset += MaximumSnapshotAddresses)
            {
                var count = Math.Min(MaximumSnapshotAddresses, addresses.Count - offset);
                var inputs = NativeBatch(frame, Request.Binding, addresses, offset, count);
                var values = await ReadValuesAsync(
                        frame,

                        // WHY: ReadValuesAsync prepares synchronously and fully materializes before
                        // these loop coordinates or the retained header can change.
                        () => BuildSnapshot(
                            addresses,

                            // ReSharper disable once AccessToModifiedClosure
                            offset,

                            // ReSharper disable once AccessToModifiedClosure
                            count,

                            // ReSharper disable once AccessToModifiedClosure
                            header,
                            anchors,
                            canonical),
                        inputs,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (offset == 0)
                {
                    baseline[0] = Snapshot(Version.Property, values[0]);
                    baseline[1] = Snapshot(Incarnation.Property, values[1]);
                    baseline[2] = true;
                    header ??= new SnapshotHeader(baseline[0], baseline[1]);
                }

                for (var index = 0; index < count; index++)
                {
                    baseline[3 + offset + index] = values[3 + index];
                }

                if (offset + count == addresses.Count)
                {
                    break;
                }
            }

            return baseline;
        }

        private async ValueTask<bool> ReadParticipationAsync(
            MySqlGraphMutationScope frame,
            IReadOnlyList<GraphSourceDescriptor> chain,
            int level,
            Func<IQueryable> rootFactory,
            bool physicalAddress,
            SnapshotHeader header,
            IReadOnlyList<SnapshotAnchor>? anchors,
            CancellationToken cancellationToken,
            MySqlGraphNativeReadDependency.RowInputs? nativeInputs = null
        )
        {
            var source = chain[level];
            RequireCovered(source, anchors);

            if (!GraphSourceScope.IsAuxiliary(source.Kind))
            {
                var values = await ReadValuesAsync(
                        frame,
                        () => BuildAnchored(
                            [
                                Expression.Convert(MySqlGraphSourceQuery.Any(rootFactory()), typeof(object)),
                            ],
                            header,
                            anchors),
                        nativeInputs,
                        cancellationToken)
                    .ConfigureAwait(false);

                frame.Execution.AcquireTransition();

                return values[3] is true;
            }

            // WHY: Only one ordinary parent candidate and one seek position survive recursion.
            // Current physical parent pages cannot stand in for an older ordinary RR population.
            frame.Execution.Retain(2);
            Exception? failure = null;
            var result = false;

            try
            {
                // WHY: A genuine complete native PK point needs no decoded seek position.
                // Scanned ordinary parents retain the existing strict decoded After cursor.
                var locator = physicalAddress && nativeInputs is not null
                    ? Array.Empty<IProperty>()
                    : MySqlGraphSourceQuery.Locator(source);

                var role = GraphSourceScope.OwnerRole(source);
                var ownerKey = role.KeyBinding ?? throw Invariant("An auxiliary owner key is absent.");
                object?[]? position = null;

                while (true)
                {
                    IQueryable<object?[]> PrepareChild()
                    {
                        var root = physicalAddress && nativeInputs is not null
                            ? rootFactory()

                            // WHY: ReadValuesAsync consumes this preparation before the awaited page
                            // completes; position changes only after that complete observation.
                            // ReSharper disable once AccessToModifiedClosure
                            : MySqlGraphWriterSourceQuery.After(rootFactory(), frame, source, position);

                        var row = Expression.Parameter(root.ElementType, "ordinaryChild");
                        var payload = new Expression[1 + locator.Count + ownerKey.Components.Count];
                        payload[0] = Expression.Convert(MySqlGraphSourceQuery.Any(root), typeof(object));

                        for (var index = 0; index < locator.Count; index++)
                        {
                            payload[index + 1] = FirstValue(
                                root,
                                row,
                                MySqlGraphProjection.Property(row, locator[index]));
                        }

                        for (var index = 0; index < ownerKey.Components.Count; index++)
                        {
                            payload[1 + locator.Count + index] = FirstValue(
                                root,
                                row,
                                MySqlGraphProjection.Component(ownerKey.Components[index], row));
                        }

                        return BuildAnchored(payload, header, anchors);
                    }

                    var values = await ReadValuesAsync(frame, PrepareChild, nativeInputs, cancellationToken)
                        .ConfigureAwait(false);

                    if (values[3] is not true)
                    {
                        break;
                    }

                    frame.Execution.AcquireTransition();
                    var next = new object?[locator.Count];

                    for (var index = 0; index < next.Length; index++)
                    {
                        next[index] = Snapshot(locator[index], values[4 + index]);
                    }

                    var parts = new object?[ownerKey.Components.Count];

                    for (var index = 0; index < parts.Length; index++)
                    {
                        parts[index] = values[4 + locator.Count + index];
                    }

                    var owner = MySqlGraphProjection.Compose(ownerKey, parts);
                    var parent = chain[level + 1];
                    result = await ReadParticipationAsync(
                            frame,
                            chain,
                            level + 1,
                            () => ParentRoot(parent, role, owner, anchors),
                            false,
                            header,
                            anchors,
                            cancellationToken,
                            nativeInputs)
                        .ConfigureAwait(false);

                    if (result || physicalAddress)
                    {
                        break;
                    }

                    position = next;
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, 2, failure);
            GraphReadCleanup.Throw(failure);

            return result;
        }

        private IQueryable AddressRoot(
            SourceAddress address,
            IReadOnlyList<SnapshotAnchor>? anchors
        )
        {
            RequireCovered(address.Source, anchors);
            var root = MySqlGraphSourceQuery.Root(Request.Binding.Context, address.Source.Metadata);
            root = address.NativeInputs is not null
                ? address.NativeRoot(Request.Binding, root)
                : MySqlGraphSourceQuery.Addresses(
                    root,
                    address.Locator,
                    [new MySqlGraphCandidate(address.Values.ToArray())]);

            return MySqlGraphSourceQuery.Root(root, address.Source, GraphOperand);
        }

        private IQueryable CanonicalPrincipalRoot(
            SourceAddress address,
            MySqlGraphNativeProofGuard.CanonicalPrincipalProof canonical,
            IReadOnlyList<SnapshotAnchor>? anchors
        )
        {
            canonical.ValidateCurrent(canonical.Frame, address.Source);
            RequireCovered(address.Source, anchors);

            if (!ReferenceEquals(Request.Binding, canonical.Binding)
                || !ReferenceEquals(address.Source, canonical.Source))
            {
                throw Invariant("The canonical principal address substituted its original binding or purpose.");
            }

            // WHY: Canonical navigation uses the real Host EF population. Node.WhereSource
            // controls Graph membership, while the original proof protects selected Host key facts.
            var root = MySqlGraphSourceQuery.Root(Request.Binding.Context, address.Source.Metadata);
            root = address.NativeRoot(Request.Binding, root);

            return MySqlGraphSourceQuery.ScopeOnly(root, address.Source, GraphOperand);
        }

        private IQueryable ParentRoot(
            GraphSourceDescriptor parent,
            GraphRoleDescriptor ownerRole,
            object owner,
            IReadOnlyList<SnapshotAnchor>? anchors
        )
        {
            RequireCovered(parent, anchors);
            var key = ownerRole.KeyBinding ?? throw Invariant("An auxiliary owner key is absent.");

            // WHY: Each command receives another detached key instance. A Host parameter
            // callback cannot mutate the retained ordinary owner or the next parent-page predicate.
            var parameter = MySqlGraphProjection.Compose(key, MySqlGraphProjection.Split(key, owner));
            var root = MySqlGraphSourceQuery.Root(Request.Binding.Context, parent.Metadata);
            var row = Expression.Parameter(root.ElementType, "ordinaryParent");
            var predicate = MySqlGraphCanonicalIdentity.FeatureOwnerValue(
                Request.Binding.Descriptor,
                parent,
                row,
                ownerRole,
                parameter,
                PrincipalRoot);

            root = MySqlGraphSourceQuery.Where(root, Expression.Lambda(predicate, row));

            // WHY: A no-scope auxiliary root is already bounded by its complete typed owner.
            // Its membership is still contingent on every recursively resolved scoped parent.
            return MySqlGraphSourceQuery.Root(root, parent, GraphOperand);

            IQueryable PrincipalRoot(
                GraphSourceDescriptor source
            )
            {
                RequireCovered(source, anchors);

                if (GraphSourceScope.IsAuxiliary(source.Kind)
                    && source.GraphKey is null)
                {
                    throw Invariant("A selected principal cannot bypass an auxiliary owner scope.");
                }

                return MySqlGraphSourceQuery.Root(Request.Binding.Context, source, GraphOperand);
            }
        }

        private void RequireCovered(
            GraphSourceDescriptor source,
            IReadOnlyList<SnapshotAnchor>? anchors
        )
        {
            if (!Request.Binding.Descriptor.Sources.Any(candidate => ReferenceEquals(candidate, source))
                || !(anchors is null
                    ? Covers(Request.Proof, source)
                    : anchors.Any(anchor => Covers(anchor.Domain.Request.Proof, source))))
            {
                throw Invariant("An ordinary source is outside its explicitly protected header union.");
            }
        }

        private IQueryable<object?[]> BuildSnapshot(
            IReadOnlyList<SourceAddress> addresses,
            int offset,
            int count,
            SnapshotHeader? header,
            IReadOnlyList<SnapshotAnchor>? anchors,
            MySqlGraphNativeProofGuard.CanonicalPrincipalProof? canonical
        )
        {
            var payload = new Expression[count];

            for (var index = 0; index < count; index++)
            {
                var address = addresses[offset + index];
                var root = canonical is null
                    ? AddressRoot(address, anchors)
                    : CanonicalPrincipalRoot(address, canonical, anchors);

                payload[index] = Expression.Convert(MySqlGraphSourceQuery.Any(root), typeof(object));
            }

            return BuildAnchored(payload, header, anchors);
        }

        private IQueryable<object?[]> BuildAnchored(
            Expression[] payload,
            SnapshotHeader? capturedHeader,
            IReadOnlyList<SnapshotAnchor>? anchors
        )
        {
            var root = Version.SnapshotRoot;
            var incarnationRoot = Incarnation.SnapshotRoot;

            if (capturedHeader is { } header)
            {
                root = HeaderRoot(Version, header.Version);
                incarnationRoot = HeaderRoot(Incarnation, header.Incarnation);
            }

            var row = Expression.Parameter(root.ElementType, "proofOwner");
            var incarnation = Expression.Parameter(incarnationRoot.ElementType, "incarnationOwner");
            var values = new Expression[3 + payload.Length];
            values[0] = Expression.Convert(MySqlGraphProjection.Property(row, Version.Property), typeof(object));
            values[1] = FirstValue(
                incarnationRoot,
                incarnation,
                MySqlGraphProjection.Property(incarnation, Incarnation.Property));

            var intact = MySqlGraphSourceQuery.Any(incarnationRoot);

            if (anchors is not null)
            {
                // WHY: BuildAnchored folds anchors operands into the native expression tree in their current order.
                // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                for (var index = 0; index < anchors.Count; index++)
                {
                    var anchor = anchors[index];
                    intact = Expression.AndAlso(
                        intact,
                        Expression.AndAlso(
                            MySqlGraphSourceQuery.Any(HeaderRoot(anchor.Domain.Version, anchor.Header.Version)),
                            MySqlGraphSourceQuery.Any(
                                HeaderRoot(
                                    anchor.Domain.Incarnation,
                                    anchor.Header.Incarnation))));
                }
            }

            values[2] = Expression.Convert(intact, typeof(object));

            for (var index = 0; index < payload.Length; index++)
            {
                values[index + 3] = payload[index];
            }

            return MySqlGraphSourceQuery.Select<object?[]>(
                root,
                Expression.Lambda(Expression.NewArrayInit(typeof(object), values), row));
        }

        private static IQueryable HeaderRoot(
            MySqlGraphHostProofStore.Component component,
            object? value
        ) => MySqlGraphSourceQuery.Addresses(
            component.SnapshotRoot,
            [component.Property],
            [new MySqlGraphCandidate([Snapshot(component.Property, value)])]);

        private static Expression FirstValue(
            IQueryable root,
            ParameterExpression row,
            Expression value
        ) => MySqlGraphSourceQuery.First(root, Expression.Lambda(Expression.Convert(value, typeof(object)), row));

        private static MySqlGraphNativeReadDependency.RowInputs? NativeBatch(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            IReadOnlyList<SourceAddress> addresses,
            int offset,
            int count
        )
        {
            if (count == 0)
            {
                return null;
            }

            var first = addresses[offset].NativeInputs;
            first?.RequireCurrent(frame, binding.Descriptor);

            for (var index = 1; index < count; index++)
            {
                var current = addresses[offset + index].NativeInputs;

                if (first is null
                    && current is null)
                {
                    continue;
                }

                if (first is null
                    || current is null)
                {
                    throw Invariant("A source snapshot batch cannot mix decoded and genuine native address inputs.");
                }

                first.RequireSameSourcePage(current);
            }

            return first;
        }

        private static async ValueTask<object?[]> ReadValuesAsync(
            MySqlGraphMutationScope frame,
            Func<IQueryable<object?[]>> prepare,
            MySqlGraphNativeReadDependency.RowInputs? nativeInputs,
            CancellationToken cancellationToken
        )
        {
            MySqlGraphRows<object?[]>? rows = null;
            MySqlGraphMutationScope.NativeObservation? processing = null;
            object?[]? values = null;
            Exception? failure = null;

            try
            {
                if (nativeInputs is not null)
                {
                    processing = frame.BeginNativeScalarObservation(cancellationToken);

                    if (!ReferenceEquals(nativeInputs.Frame, frame))
                    {
                        throw Invariant("The native source address belongs to another actual mutation frame.");
                    }

                    nativeInputs.RequireCurrent();
                    rows = await MySqlGraphRows<object?[]>
                        .ReadDependencyAsync(
                            prepare(),
                            frame.Execution,
                            2,
                            nativeInputs.Dependency,
                            processing.Value,
                            cancellationToken)
                        .ConfigureAwait(false);

                    processing.Value.RequireScalarCurrent(frame, cancellationToken);
                }
                else
                {
                    rows = await MySqlGraphRows<object?[]>
                        .ReadAsync(
                            prepare(),
                            frame.Execution,
                            2,
                            frame.Lease,
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                frame.Validate(cancellationToken);

                if (rows is not { Count: 1 }
                    || rows[0][2] is not true)
                {
                    throw Invariant("The ordinary Host snapshot lost its unique captured proof-owner anchor.");
                }

                values = rows[0];
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            var cleanup = GraphReadCleanup.Capture(rows, null);

            if (cleanup is not null)
            {
                failure = MySqlGraphMutationCleanup.Append(frame.Boundary, failure, cleanup);
            }

            if (processing is { } observation)
            {
                try
                {
                    observation.Dispose();
                }
                catch (Exception secondary)
                {
                    failure = MySqlGraphMutationCleanup.Append(frame.Boundary, failure, secondary);
                }
            }

            GraphReadCleanup.Throw(failure);

            return values ?? throw Invariant("The ordinary anchored scalar projection is absent.");
        }
    }
}
