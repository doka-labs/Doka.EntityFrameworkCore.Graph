namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns one mutation's native baseline comparisons, lifetime checks and verified successor values.</summary>
/// <remarks>
/// Callers still own actual original/derived effect verification. Selecting an advancing observation
/// adds a mandatory native successor check; it neither grants mutation permission nor generates stamps.
/// </remarks>
internal sealed class MySqlGraphNativeProofGuard : IDisposable
{
    private readonly List<Observation> _observations = [];

    private readonly Dictionary<MySqlGraphHostProofAuthority.ProofProgress, int> _retirements =
        new(ReferenceEqualityComparer.Instance);

    private readonly MySqlGraphMutationScope _scope;
    private readonly List<SourceBeforePage> _sourcePages = [];
    private readonly List<SourceRead> _sourceReads = [];
    private MySqlGraphFeatureProtection.DomainResolution[] _domainResolutions = [];
    private MySqlGraphRuntimeFacts? _facts;
    private MySqlGraphHostProofAuthority.ProofOperation? _journal;
    private MySqlGraphHostDomainProtection.OwnerAbsence[] _ownerAbsences = [];
    private MySqlGraphHostDomainProtection? _protection;
    private bool _readingSourceBefore;
    private long _reservedClosures;
    private long _reservedRetirements;
    private Stage _stage;

    /// <summary>Creates the cleanup owner before asynchronous protection can retain any finite state.</summary>
    internal MySqlGraphNativeProofGuard(
        MySqlGraphMutationScope scope
    )
    {
        scope.Validate(scope.Execution.CancellationToken);
        var authority = scope.Lease.HostProofAuthority;

        if (authority is not { ObservedEfBirth: true, IsRetired: false }
            || scope.NativeFrame is null
            || scope.Lease.NativeTransaction is not { } native
            || !authority.Matches(scope.Lease.NativeConnection, native))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.IncompatibleReadView,
                "A selected native proof requires its actual early observed Host transaction.");
        }

        _scope = scope;
        Authority = authority;
        Observations = _observations.AsReadOnly();
    }

    /// <summary>Gets the native transaction lifecycle owner, without granting an EF child loan.</summary>
    internal MySqlGraphHostProofAuthority Authority { get; }

    /// <summary>Gets real protected observations in the same order as the closed request set.</summary>
    internal IReadOnlyList<Observation> Observations { get; }

    /// <summary>Releases borrowed observations and this execution's accounting exactly once.</summary>
    public void Dispose()
    {
        if (_stage is Stage.Disposed)
        {
            return;
        }

        _stage = Stage.Disposed;
        Exception? failure = null;

        while (_sourcePages.Count != 0)
        {
            DisposeOwner(_sourcePages[^1]);
        }

        _sourceReads.Clear();
        DisposeOwner(_protection);
        _protection = null;
        DisposeOwner(_journal);
        _journal = null;
        _facts = null;
        _observations.Clear();
        _retirements.Clear();

        if (_reservedRetirements != 0)
        {
            var reserved = _reservedRetirements;
            _reservedRetirements = 0;
            failure = MySqlGraphMutationCleanup.Release(_scope.Boundary, _scope.Execution, reserved, failure);
        }

        Array.Clear(_domainResolutions);
        _domainResolutions = [];
        Array.Clear(_ownerAbsences);
        _ownerAbsences = [];

        if (_reservedClosures != 0)
        {
            var reserved = _reservedClosures;
            _reservedClosures = 0;
            failure = MySqlGraphMutationCleanup.Release(_scope.Boundary, _scope.Execution, reserved, failure);
        }

        GraphReadCleanup.Throw(failure);

        return;

        void DisposeOwner(
            IDisposable? owner
        )
        {
            try
            {
                owner?.Dispose();
            }
            catch (Exception cleanup)
            {
                Authority.Retire();

                if (_scope.Boundary.PrimaryFailure is not null
                    || failure is not null)
                {
                    _scope.Boundary.RecordCleanup(cleanup);
                }
                else
                {
                    // WHY: The outer unit promotes this exact first disposal failure. This
                    // owner records only independent later failures, avoiding duplicate publication.
                    failure = cleanup;
                }
            }
        }
    }

    /// <summary>Captures the actual native failure profile before any applicability protection read.</summary>
    internal async ValueTask PrepareNativeAsync(
        CancellationToken cancellationToken
    )
    {
        if (_stage is not Stage.Created)
        {
            throw Invariant("Prepare the actual native profile before closing proof protection.");
        }

        _scope.Validate(cancellationToken);
        _facts ??= await _scope
            .GetRuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Resolves frozen parent inputs before any baseline, retaining the actual native failure profile.
    /// </summary>
    internal async ValueTask<MySqlGraphFeatureProtection.DomainResolution> ResolveDomainsAsync(
        GraphBinding binding,
        GraphSourceDescriptor source,
        object typedOwnerModel,
        CancellationToken cancellationToken
    )
    {
        if (_stage is not Stage.Created)
        {
            throw Invariant("Resolve the complete native parent domain set before acquiring ordinary baselines.");
        }

        _scope.RequireHostBinding(binding);
        _facts ??= await _scope
            .GetRuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        return await MySqlGraphFeatureProtection
            .ResolveDomainsAsync(
                _scope,
                binding,
                source,
                typedOwnerModel,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Captures all ordinary baselines and native predecessors before any caller-owned effect.</summary>
    internal ValueTask ProtectAsync(
        IReadOnlyList<MySqlGraphHostDomainProtection.DomainRequest> requests,
        CancellationToken cancellationToken
    ) => ProtectAsync(
        requests,
        Array.Empty<MySqlGraphFeatureProtection.DomainResolution>(),
        Array.Empty<MySqlGraphHostDomainProtection.OwnerAbsence>(),
        cancellationToken);

    /// <summary>Borrows genuine native owner-domain closures without treating them as captured B or P.</summary>
    internal ValueTask ProtectAsync(
        IReadOnlyList<MySqlGraphHostDomainProtection.DomainRequest> requests,
        IReadOnlyList<MySqlGraphFeatureProtection.DomainResolution> domainResolutions,
        CancellationToken cancellationToken
    ) => ProtectAsync(
        requests,
        domainResolutions,
        Array.Empty<MySqlGraphHostDomainProtection.OwnerAbsence>(),
        cancellationToken);

    /// <summary>Borrows protected missing-owner candidates without creating baseline or journal observations.</summary>
    internal async ValueTask ProtectAsync(
        IReadOnlyList<MySqlGraphHostDomainProtection.DomainRequest> requests,
        IReadOnlyList<MySqlGraphFeatureProtection.DomainResolution> domainResolutions,
        IReadOnlyList<MySqlGraphHostDomainProtection.OwnerAbsence> ownerAbsences,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_stage is Stage.Disposed, this);

        if (_stage is not Stage.Created
            || (requests.Count == 0 && domainResolutions.Count == 0 && ownerAbsences.Count == 0))
        {
            throw Invariant("Native proof protection requires its closed domains or genuine native owner absence.");
        }

        _stage = Stage.Protecting;
        var reserved = checked((long)domainResolutions.Count + ownerAbsences.Count);
        _scope.Execution.Retain(reserved);
        _reservedClosures = reserved;
        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        _domainResolutions = domainResolutions.ToArray();
        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        _ownerAbsences = ownerAbsences.ToArray();
        RequireDomainResolutions();

        // WHY: Recheck the owner-held array on each iteration; disposal clears and replaces this proof state.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _ownerAbsences.Length; index++)
        {
            await _ownerAbsences[index]
                .RequireAbsentAsync(_scope, cancellationToken)
                .ConfigureAwait(false);
        }

        if (requests.Count == 0
            && _domainResolutions.Any(resolution => resolution.Domains.Count != 0))
        {
            throw Invariant("Native matching graph domains cannot be omitted from the closed proof request set.");
        }

        _facts ??= await _scope
            .GetRuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        if (requests.Count != 0)
        {
            _protection = await MySqlGraphHostDomainProtection
                .AcquireAsync(_scope, requests, cancellationToken)
                .ConfigureAwait(false);

            _journal = Authority.BeginProofOperation(_scope.NativeFrame!, _scope.Execution);
        }

        for (var index = 0; index < requests.Count; index++)
        {
            var request = requests[index];
            var witness = (_protection ?? throw Invariant("The actual closed proof protection is absent."))
                .Witnesses[index];

            var version = await request
                .Storage
                .Version
                .CompareCurrentAsync(
                    _scope,
                    request.Storage.Version.Property,
                    witness.SnapshotVersion,
                    cancellationToken)
                .ConfigureAwait(false);

            var incarnation = ReferenceEquals(request.Storage.Version, request.Storage.Incarnation)
                ? version
                : await request
                    .Storage
                    .Incarnation
                    .CompareCurrentAsync(
                        _scope,
                        request.Storage.Incarnation.Property,
                        witness.SnapshotIncarnation,
                        cancellationToken)
                    .ConfigureAwait(false);

            var progress = await ObserveAsync(request, version, incarnation, witness, cancellationToken)
                .ConfigureAwait(false);

            _observations.Add(new Observation(request, progress, witness));
        }

        // WHY: Recheck the owner-held array on each iteration; disposal clears and replaces this proof state.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _domainResolutions.Length; index++)
        {
            var resolution = _domainResolutions[index];

            for (var domainIndex = 0; domainIndex < resolution.Domains.Count; domainIndex++)
            {
                _ = await SelectSourceObservationsAsync(
                        resolution.Binding,
                        resolution.Source,
                        resolution.Domains[domainIndex],
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        _scope.Validate(cancellationToken);
        _stage = Stage.Protected;
    }

    /// <summary>Validates the same real protection before lending its caller-owned persistence step.</summary>
    internal void Validate()
    {
        ObjectDisposedException.ThrowIf(_stage is Stage.Disposed, this);

        if (_stage is not (Stage.Protected or Stage.SourcesSealed))
        {
            throw Invariant("Native proof protection has not completed or no longer admits forward work.");
        }

        RequireDomainResolutions();

        if (_protection is { } protection)
        {
            protection.Validate();
        }
        else
        {
            _scope.Validate(_scope.Execution.CancellationToken);
        }
    }

    /// <summary>Checks only already captured native predecessors, without a new baseline or successor.</summary>
    /// <param name="cancellationToken">Cancels the existing captured-proof verification reads.</param>
    internal async ValueTask ValidateCapturedProofsAsync(
        CancellationToken cancellationToken
    )
    {
        Validate();
        await RequirePredecessorsAsync(_observations, cancellationToken)
            .ConfigureAwait(false);

        Validate();
    }

    /// <summary>Binds all actual protecting proofs to the existing operation owner's canonical graph operand.</summary>
    internal ValueTask<SourceRead> OpenSourceReadAsync(
        MySqlGraphWriteProtection owner,
        GraphSourceDescriptor source,
        CancellationToken cancellationToken
    ) => SourceRead.BindAsync(this, owner, source, cancellationToken);

    /// <summary>Observes finite participation under the captured ordinary header and native predecessors.</summary>
    internal ValueTask<SourceBeforePage> ObserveSourceBeforeAsync(
        SourceRead read,
        IReadOnlyList<MySqlGraphHostDomainProtection.SourceAddress> addresses,
        CancellationToken cancellationToken
    ) => SourceBeforePage.ReadAsync(this, read, addresses, cancellationToken);

    /// <summary>Borrows original headers for one exact endpoint's canonical Host-principal purpose.</summary>
    internal ValueTask<CanonicalPrincipalProof> OpenCanonicalPrincipalProofAsync(
        MySqlGraphWriteProtection owner,
        GraphSourceDescriptor dependent,
        GraphKeyDescriptor endpoint,
        GraphSourceDescriptor principal,
        CancellationToken cancellationToken
    ) => CanonicalPrincipalProof.BindAsync(this, owner, dependent, endpoint, principal, cancellationToken);

    /// <summary>Reads canonical Host-row presence without granting Graph source participation.</summary>
    internal ValueTask<SourceBeforePage> ObserveCanonicalPrincipalBeforeAsync(
        CanonicalPrincipalProof proof,
        IReadOnlyList<MySqlGraphHostDomainProtection.SourceAddress> addresses,
        CancellationToken cancellationToken
    ) => SourceBeforePage.ReadAsync(this, proof, addresses, cancellationToken);

    /// <summary>Closes before-source observations before the first actual original Host source statement.</summary>
    internal void SealSourceBefore()
    {
        RequireSourceBefore();

        if (_readingSourceBefore || _sourcePages.Count != 0)
        {
            throw Invariant("Finish and release every before-membership page before source effects begin.");
        }

        _stage = Stage.SourcesSealed;
    }

    private void RequireSourceBefore()
    {
        Validate();

        if (_stage is not Stage.Protected)
        {
            throw Invariant("Before-source observations have already been sealed.");
        }
    }

    private async ValueTask RequirePredecessorsAsync<TObservations>(
        TObservations observations,
        CancellationToken cancellationToken
    )
        where TObservations : IReadOnlyList<Observation>
    {
        // WHY: Owned lists and borrowed read-only projections share this loop without casts or materialization.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < observations.Count; index++)
        {
            var observation = observations[index];
            var storage = observation.Request.Storage;
            var progress = observation.Progress;
            var version = await storage
                .Version
                .CompareCurrentAsync(
                    _scope,
                    progress.VersionProperty,
                    progress.CurrentVersion,
                    cancellationToken)
                .ConfigureAwait(false);

            var incarnation = ReferenceEquals(storage.Version, storage.Incarnation)
                ? version
                : await storage
                    .Incarnation
                    .CompareCurrentAsync(
                        _scope,
                        progress.IncarnationProperty,
                        progress.CurrentIncarnation,
                        cancellationToken)
                    .ConfigureAwait(false);

            if (!version.Matches
                || !incarnation.Matches
                || version.Current is not { } currentVersion
                || incarnation.Current is not { } currentIncarnation
                || !await MySqlGraphHostProofStore
                    .SameOwnerAsync(
                        _scope,
                        progress.VersionOwner,
                        currentVersion.Owner,
                        cancellationToken)
                    .ConfigureAwait(false)
                || !await MySqlGraphHostProofStore
                    .SameOwnerAsync(
                        _scope,
                        progress.IncarnationOwner,
                        currentIncarnation.Owner,
                        cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invariant("A source read lost its originally protected native predecessor or owner.");
            }
        }
    }

    /// <summary>Correlates native proof-owner rows while their actual protected originals still exist.</summary>
    internal async ValueTask PrepareRetirementsAsync(
        IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow> rows,
        CancellationToken cancellationToken
    )
    {
        RequireSourceBefore();

        // WHY: Keep the List enumerator checks across native comparisons; disposing this guard clears _observations.
        foreach (var observation in _observations)
        {
            var progress = observation.Progress;
            var mask = _retirements.GetValueOrDefault(progress);

            // WHY: Preserve the caller collection's enumeration checks across awaited native owner comparisons.
            foreach (var row in rows)
            {
                var locator = MySqlGraphSourceQuery.Locator(row.Source);
                var table = new MySqlGraphMutationTable(
                    row.Source.Metadata,
                    _scope.Lease.Context.GetService<ISqlGenerationHelper>());

                var address = new MySqlGraphHostProofStore.OwnerAddress(
                    row.Source.Metadata,
                    table.Store,
                    progress.VersionOwner.Database,
                    locator,
                    locator
                        .Select(row.Value)
                        .ToArray());

                if ((mask & 1) == 0
                    && await MySqlGraphHostProofStore
                        .SameOwnerAsync(
                            _scope,
                            progress.VersionOwner,
                            address,
                            cancellationToken)
                        .ConfigureAwait(false))
                {
                    mask |= 1;
                }

                if ((mask & 2) == 0
                    && await MySqlGraphHostProofStore
                        .SameOwnerAsync(
                            _scope,
                            progress.IncarnationOwner,
                            address,
                            cancellationToken)
                        .ConfigureAwait(false))
                {
                    mask |= 2;
                }
            }

            if (mask != 0)
            {
                if (!_retirements.ContainsKey(progress))
                {
                    _scope.Execution.Retain(1);
                    _reservedRetirements++;
                }

                _retirements[progress] = mask;
            }
        }
    }

    /// <summary>Requires actual absence only for owners correlated before their verified deletion.</summary>
    internal async ValueTask VerifyAndRetireAsync(
        IReadOnlyList<Observation> advancing,
        CancellationToken cancellationToken
    )
    {
        Validate();

        if (_stage is not Stage.SourcesSealed)
        {
            throw Invariant("Retirement requires sealed actual before-source observations.");
        }

        var required = new HashSet<MySqlGraphHostProofAuthority.ProofProgress>(ReferenceEqualityComparer.Instance);

        // WHY: Require each advancing observation to belong to this guard before adding its progress to the required
        // set.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var observationIndex = 0; observationIndex < advancing.Count; observationIndex++)
        {
            var observation = advancing[observationIndex];

            if (!_observations.Contains(observation))
            {
                throw Invariant("A lifecycle observation belongs to another actual proof guard.");
            }

            required.Add(observation.Progress);
        }

        var verified = new HashSet<MySqlGraphHostProofAuthority.ProofProgress>(ReferenceEqualityComparer.Instance);

        // WHY: Keep the List enumerator checks across native verification awaits; disposing this guard clears
        // _observations.
        foreach (var observation in _observations)
        {
            var progress = observation.Progress;

            if (!verified.Add(progress))
            {
                continue;
            }

            var mask = _retirements.GetValueOrDefault(progress);

            if (mask == 0)
            {
                await VerifyProgressAsync(
                        observation,
                        required.Contains(progress),
                        requireUnchanged: false,
                        cancellationToken)
                    .ConfigureAwait(false);

                continue;
            }

            var storage = observation.Request.Storage;
            var version = await storage
                .Version
                .CompareCurrentAsync(
                    _scope,
                    progress.VersionProperty,
                    progress.CurrentVersion,
                    cancellationToken)
                .ConfigureAwait(false);

            var incarnation = ReferenceEquals(storage.Version, storage.Incarnation)
                ? version
                : await storage
                    .Incarnation
                    .CompareCurrentAsync(
                        _scope,
                        progress.IncarnationProperty,
                        progress.CurrentIncarnation,
                        cancellationToken)
                    .ConfigureAwait(false);

            var actualRetired = (version.Current is null
                    ? 1
                    : 0)
                | (incarnation.Current is null
                    ? 2
                    : 0);

            if ((actualRetired & ~mask) != 0)
            {
                throw Invariant("An absent lifecycle owner was not correlated before its deletion.");
            }

            if (actualRetired == 0)
            {
                await VerifyProgressAsync(
                        observation,
                        required.Contains(progress),
                        requireUnchanged: false,
                        cancellationToken)
                    .ConfigureAwait(false);

                continue;
            }

            mask = actualRetired;

            if (((mask & 1) == 0
                    && (required.Contains(progress)
                        ? version.Matches
                        : !version.Matches))
                || ((mask & 2) == 0 && !incarnation.Matches))
            {
                throw Invariant("A surviving component failed its actual lifecycle successor requirement.");
            }

            if ((version.Current is { } currentVersion
                    && !await MySqlGraphHostProofStore
                        .SameOwnerAsync(
                            _scope,
                            progress.VersionOwner,
                            currentVersion.Owner,
                            cancellationToken)
                        .ConfigureAwait(false))
                || (incarnation.Current is { } currentIncarnation
                    && !await MySqlGraphHostProofStore
                        .SameOwnerAsync(
                            _scope,
                            progress.IncarnationOwner,
                            currentIncarnation.Owner,
                            cancellationToken)
                        .ConfigureAwait(false)))
            {
                throw Invariant("A lifecycle retirement replaced a surviving protected proof owner.");
            }

            _journal!.Retire(progress);
        }

        foreach (var absence in _ownerAbsences)
        {
            await absence
                .RequireAbsentAsync(_scope, cancellationToken)
                .ConfigureAwait(false);
        }

        _scope.Validate(cancellationToken);
        _stage = Stage.Verified;
    }

    /// <summary>Verifies every native successor after the caller's actual effect readback has succeeded.</summary>
    /// <param name="advancing">Actual affected observations whose mapped proof must advance.</param>
    /// <param name="cancellationToken">Cancels forward native verification.</param>
    internal ValueTask VerifyAndAdvanceAsync(
        IReadOnlyList<Observation> advancing,
        CancellationToken cancellationToken
    ) => VerifyAsync(advancing, requireUnchanged: false, cancellationToken);

    /// <summary>Verifies a real protected no-op that executed no original Host source statement.</summary>
    internal ValueTask VerifyUnchangedAsync(
        CancellationToken cancellationToken
    ) => VerifyAsync(Array.Empty<Observation>(), requireUnchanged: true, cancellationToken);

    private async ValueTask VerifyAsync(
        IReadOnlyList<Observation> advancing,
        bool requireUnchanged,
        CancellationToken cancellationToken
    )
    {
        Validate();

        if (_stage is not Stage.SourcesSealed)
        {
            throw Invariant("Seal before-source observations before verifying actual effects.");
        }

        var required = new HashSet<MySqlGraphHostProofAuthority.ProofProgress>(ReferenceEqualityComparer.Instance);

        // WHY: VerifyAsync checks advancing in stored order and stops at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < advancing.Count; index++)
        {
            var observation = advancing[index];

            if (!_observations.Contains(observation))
            {
                throw Invariant("An advancing observation belongs to another actual proof guard.");
            }

            required.Add(observation.Progress);
        }

        var verified = new HashSet<MySqlGraphHostProofAuthority.ProofProgress>(ReferenceEqualityComparer.Instance);

        // WHY: VerifyAsync walks _observations in stored order, completing each native operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _observations.Count; index++)
        {
            var observation = _observations[index];

            if (verified.Add(observation.Progress))
            {
                await VerifyProgressAsync(
                        observation,
                        required.Contains(observation.Progress),
                        requireUnchanged,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        // WHY: Recheck the owner-held array on each iteration; disposal clears and replaces this proof state.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _ownerAbsences.Length; index++)
        {
            await _ownerAbsences[index]
                .RequireAbsentAsync(_scope, cancellationToken)
                .ConfigureAwait(false);
        }

        _scope.Validate(cancellationToken);
        _stage = Stage.Verified;
    }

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

    private void RequireDomainResolutions()
    {
        // WHY: Recheck the owner-held array on each iteration; disposal clears and replaces this proof state.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _domainResolutions.Length; index++)
        {
            var resolution = _domainResolutions[index];
            resolution.RequireCurrent(_scope, resolution.Binding, resolution.Source);
        }
    }

    private async ValueTask<IReadOnlyList<Observation>> SelectSourceObservationsAsync(
        GraphBinding binding,
        GraphSourceDescriptor source,
        object graphOperand,
        CancellationToken cancellationToken
    )
    {
        var selected = new List<Observation>();

        // WHY: SelectSourceObservationsAsync walks binding.Descriptor.HostReadProofs in stored order, completing each
        // native operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var proofIndex = 0; proofIndex < binding.Descriptor.HostReadProofs.Count; proofIndex++)
        {
            var proof = binding.Descriptor.HostReadProofs[proofIndex];

            if (!proof.SourcePaths.Contains(source.Path, StringComparer.Ordinal)
                && !ReferenceEquals(proof.OwnerSource, source))
            {
                continue;
            }

            var requested = MySqlGraphHostProofStore.Bind(binding, proof, graphOperand);
            var covered = false;

            // WHY: SelectSourceObservationsAsync walks _observations in stored order, completing each native
            // operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _observations.Count; index++)
            {
                var observation = _observations[index];

                if (!ReferenceEquals(observation.Request.Binding, binding)
                    || !ReferenceEquals(observation.Request.Proof, proof))
                {
                    continue;
                }

                var progress = observation.Progress;

                if (await requested
                        .Version
                        .ContainsOwnerAsync(_scope, progress.VersionOwner, cancellationToken)
                        .ConfigureAwait(false)
                    && await requested
                        .Incarnation
                        .ContainsOwnerAsync(
                            _scope,
                            progress.IncarnationOwner,
                            cancellationToken)
                        .ConfigureAwait(false))
                {
                    selected.Add(observation);
                    covered = true;
                }
            }

            if (!covered)
            {
                throw Invariant("A source's declared proof has no actual protected canonical graph domain.");
            }
        }

        if (selected.Count == 0)
        {
            throw Invariant("The actual source has no protected owner or complete source coverage.");
        }

        return selected.AsReadOnly();
    }

    private async ValueTask<MySqlGraphHostProofAuthority.ProofProgress> ObserveAsync(
        MySqlGraphHostDomainProtection.DomainRequest request,
        MySqlGraphHostProofStore.CurrentComparison version,
        MySqlGraphHostProofStore.CurrentComparison incarnation,
        MySqlGraphHostDomainProtection.DomainWitness baseline,
        CancellationToken cancellationToken
    )
    {
        var currentVersion = version.Current ?? throw Invariant("The protected Host version owner disappeared.");
        var currentIncarnation = incarnation.Current
            ?? throw Invariant("The protected Host incarnation owner disappeared.");

        var touchedOwner = false;

        for (var index = 0; index < _journal!.Candidates.Count; index++)
        {
            var candidate = _journal.Candidates[index];
            var sameVersionOwner = await MySqlGraphHostProofStore
                .SameOwnerAsync(
                    _scope,
                    candidate.VersionOwner,
                    currentVersion.Owner,
                    cancellationToken)
                .ConfigureAwait(false);

            var sameIncarnationOwner = await MySqlGraphHostProofStore
                .SameOwnerAsync(
                    _scope,
                    candidate.IncarnationOwner,
                    currentIncarnation.Owner,
                    cancellationToken)
                .ConfigureAwait(false);

            var sameVersion = sameVersionOwner
                && SameColumn(
                    candidate.VersionProperty,
                    candidate.VersionOwner,
                    currentVersion.Property,
                    currentVersion.Owner);

            var sameIncarnation = sameIncarnationOwner
                && SameColumn(
                    candidate.IncarnationProperty,
                    candidate.IncarnationOwner,
                    currentIncarnation.Property,
                    currentIncarnation.Owner);

            if (!candidate.HasBaseline
                && (sameVersionOwner || sameIncarnationOwner))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.IncompatibleReadView,
                    "This Host transaction initialized a selected private proof without an ordinary baseline. "
                    + "Complete this Host transaction before an ordinary dependency read uses that proof.");
            }

            if (candidate.Retired
                && (sameVersionOwner || sameIncarnationOwner))
            {
                throw Invariant("A retired native lifetime cannot supply a new proof predecessor.");
            }

            if (sameVersion && sameIncarnation)
            {
                if (!candidate.Published
                    && (!version.Matches || !incarnation.Matches))
                {
                    throw Invariant("The ordinary Host baseline differs from its protected current proof.");
                }

                _journal.Use(candidate, request.Binding.Descriptor, request.Proof);
                var current = await request
                    .Storage
                    .Version
                    .CompareCurrentAsync(
                        _scope,
                        candidate.VersionProperty,
                        candidate.CurrentVersion,
                        cancellationToken)
                    .ConfigureAwait(false);

                var lifetime = ReferenceEquals(request.Storage.Version, request.Storage.Incarnation)
                    ? current
                    : await request
                        .Storage
                        .Incarnation
                        .CompareCurrentAsync(
                            _scope,
                            candidate.IncarnationProperty,
                            candidate.CurrentIncarnation,
                            cancellationToken)
                        .ConfigureAwait(false);

                if (!current.Matches
                    || !lifetime.Matches)
                {
                    throw Invariant("The native Host proof differs from its verified own-write predecessor.");
                }

                return candidate;
            }

            touchedOwner |= candidate.Published && (sameVersionOwner || sameIncarnationOwner);
        }

        if (touchedOwner)
        {
            throw Invariant("An already written native owner cannot supply a late unrelated proof baseline.");
        }

        if (!version.Matches
            || !incarnation.Matches)
        {
            throw Invariant("The ordinary Host baseline differs from its protected current proof.");
        }

        return _journal.Remember(
            request.Binding.Descriptor,
            request.Proof,
            currentVersion,
            currentIncarnation,
            baseline.SnapshotVersion,
            baseline.SnapshotIncarnation);
    }

    private async ValueTask VerifyProgressAsync(
        Observation observation,
        bool requiresAdvance,
        bool requireUnchanged,
        CancellationToken cancellationToken
    )
    {
        var storage = observation.Request.Storage;
        var progress = observation.Progress;
        var version = await storage
            .Version
            .CompareCurrentAsync(
                _scope,
                progress.VersionProperty,
                progress.CurrentVersion,
                cancellationToken)
            .ConfigureAwait(false);

        var incarnation = ReferenceEquals(storage.Version, storage.Incarnation)
            ? version
            : await storage
                .Incarnation
                .CompareCurrentAsync(
                    _scope,
                    progress.IncarnationProperty,
                    progress.CurrentIncarnation,
                    cancellationToken)
                .ConfigureAwait(false);

        var nextVersion = version.Current ?? throw Invariant("The actual mutation removed a required proof owner.");
        var nextIncarnation = incarnation.Current
            ?? throw Invariant("The actual mutation removed a required lifetime.");

        if (requireUnchanged && (!version.Matches || !incarnation.Matches))
        {
            throw Invariant("A protected no-op changed its originally verified native proof.");
        }

        if (requiresAdvance && version.Matches)
        {
            throw Invariant("A real selected mutation did not advance its declared proof owner.");
        }

        // WHY: A suitable nonreusing native component may implement both V and I. A distinct
        // lifetime remains stable during an ordinary update; a combined token may advance both.
        if (!ReferenceEquals(storage.Version, storage.Incarnation)
            && !incarnation.Matches)
        {
            throw Invariant("An ordinary mutation changed its distinct proof-owner lifetime.");
        }

        if (!await MySqlGraphHostProofStore
                .SameOwnerAsync(
                    _scope,
                    progress.VersionOwner,
                    nextVersion.Owner,
                    cancellationToken)
                .ConfigureAwait(false)
            || !await MySqlGraphHostProofStore
                .SameOwnerAsync(
                    _scope,
                    progress.IncarnationOwner,
                    nextIncarnation.Owner,
                    cancellationToken)
                .ConfigureAwait(false))
        {
            throw Invariant("The actual mutation replaced its protected proof-owner lifetime.");
        }

        if (!requireUnchanged)
        {
            _journal!.Advance(
                progress,
                nextVersion,
                nextIncarnation,
                nativeSuccessorChanged: !version.Matches || !incarnation.Matches);
        }
    }

    private static bool SameColumn(
        IProperty first,
        MySqlGraphHostProofStore.OwnerAddress firstOwner,
        IProperty second,
        MySqlGraphHostProofStore.OwnerAddress secondOwner
    ) => first.GetColumnName(firstOwner.Store) == second.GetColumnName(secondOwner.Store);

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    /// <summary>Borrows one actually protected request; callers cannot fabricate membership in a guard.</summary>
    internal sealed class Observation
    {
        internal Observation(
            MySqlGraphHostDomainProtection.DomainRequest request,
            MySqlGraphHostProofAuthority.ProofProgress progress,
            MySqlGraphHostDomainProtection.DomainWitness baseline
        )
        {
            Request = request;
            Progress = progress;
            Baseline = baseline;
        }

        internal MySqlGraphHostDomainProtection.DomainRequest Request { get; }
        internal MySqlGraphHostProofAuthority.ProofProgress Progress { get; }

        /// <summary>Gets the original B witness; later membership reads may not replace it.</summary>
        internal MySqlGraphHostDomainProtection.DomainWitness Baseline { get; }
    }

    /// <summary>Borrows one real operation owner and its complete native protection union.</summary>
    internal sealed class SourceRead
    {
        private SourceRead(
            MySqlGraphNativeProofGuard guard,
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor source,
            IReadOnlyList<Observation> observations
        )
        {
            Guard = guard;
            Owner = owner;
            Source = source;
            Observations = observations;
            GraphOperand = owner.GraphKey;
        }

        /// <summary>Gets the guard owning the baseline and verified-progress observations for this read.</summary>
        internal MySqlGraphNativeProofGuard Guard { get; }

        /// <summary>Gets the write-protection operation that authorized this source read; equal keys do not replace
        /// it.</summary>
        internal MySqlGraphWriteProtection Owner { get; }

        /// <summary>Gets the borrowed original mutation frame.</summary>
        internal MySqlGraphMutationScope Frame => Owner.Frame;

        /// <summary>Gets the operation-bound graph mapping and DbContext.</summary>
        internal GraphBinding Binding => Owner.Binding;

        /// <summary>Gets the exact declared source whose current rows may be consumed.</summary>
        internal GraphSourceDescriptor Source { get; }

        /// <summary>Gets the graph-key operand captured by the write-protection operation.</summary>
        internal object GraphOperand { get; }

        /// <summary>Gets the selected source and complementary dependency proof observations.</summary>
        internal IReadOnlyList<Observation> Observations { get; }

        /// <summary>Binds the complete native protection union to the actual operation operand.</summary>
        internal static async ValueTask<SourceRead> BindAsync(
            MySqlGraphNativeProofGuard guard,
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor source,
            CancellationToken cancellationToken
        )
        {
            guard.RequireSourceBefore();

            if (guard._readingSourceBefore)
            {
                throw Invariant("Await the existing native source observation before opening another.");
            }

            guard._readingSourceBefore = true;

            try
            {
                guard.RequireSourceBefore();
                owner.ValidateSourceGuard(guard._scope, guard);
                var binding = owner.Binding;
                guard._scope.RequireHostBinding(binding);
                _ = MySqlGraphWriterSourceQuery.InspectShape(binding, source);

                // WHY: Reuse an existing source read only when it matches this binding and requested source.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < guard._sourceReads.Count; index++)
                {
                    var cached = guard._sourceReads[index];

                    if (ReferenceEquals(cached.Owner, owner)
                        && ReferenceEquals(cached.Source, source))
                    {
                        cached.ValidateCurrent(guard._scope, source);

                        return cached;
                    }
                }

                var required = GraphSourceScope.RequiredSources(binding.Descriptor, source);
                var selected = new List<Observation>();
                var seen = new HashSet<Observation>(ReferenceEqualityComparer.Instance);

                // WHY: BindAsync walks required in stored order, completing each native operation before advancing.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < required.Count; index++)
                {
                    var current = required[index];
                    _ = MySqlGraphWriterSourceQuery.InspectShape(binding, current);
                    var observations = await guard
                        .SelectSourceObservationsAsync(
                            binding,
                            current,
                            owner.GraphKey,
                            cancellationToken)
                        .ConfigureAwait(false);

                    // WHY: BindAsync appends observations entries directly in their existing traversal order.
                    // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                    for (var ordinal = 0; ordinal < observations.Count; ordinal++)
                    {
                        if (seen.Add(observations[ordinal]))
                        {
                            selected.Add(observations[ordinal]);
                        }
                    }
                }

                await guard
                    .RequirePredecessorsAsync(selected, cancellationToken)
                    .ConfigureAwait(false);

                guard.RequireSourceBefore();
                owner.ValidateSourceGuard(guard._scope, guard);
                var result = new SourceRead(guard, owner, source, selected.AsReadOnly());
                guard._sourceReads.Add(result);

                return result;
            }
            finally
            {
                guard._readingSourceBefore = false;
            }
        }

        /// <summary>Validates current readback without manufacturing another before-source observation.</summary>
        internal void ValidateCurrent(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source
        )
        {
            Guard.Validate();
            Owner.ValidateSourceGuard(frame, Guard);

            if (!ReferenceEquals(frame, Guard._scope)
                || !ReferenceEquals(Source, source)
                || !ReferenceEquals(GraphOperand, Owner.GraphKey))
            {
                throw Invariant("The source read belongs to a different actual operation, source or operand.");
            }
        }

        /// <summary>Rejects reuse of a native-domain-equivalent capability by another operation owner.</summary>
        internal void ValidateOwner(
            MySqlGraphWriteProtection owner
        )
        {
            if (!ReferenceEquals(Owner, owner))
            {
                throw Invariant("A source read cannot be lent to another operation owner.");
            }

            ValidateCurrent(owner.Frame, Source);
        }
    }

    /// <summary>Retains an exact endpoint purpose under already selected original source-proof headers.</summary>
    /// <remarks>
    /// The actual WP owner retains physical protection; this subcap creates no native-only obligation.
    /// </remarks>
    internal sealed class CanonicalPrincipalProof
    {
        private CanonicalPrincipalProof(
            SourceRead headers,
            GraphSourceDescriptor dependent,
            GraphKeyDescriptor endpoint,
            IReadOnlyList<Observation> observations
        )
        {
            Headers = headers;
            Observations = observations;
            Dependent = dependent;
            Endpoint = endpoint;
        }

        /// <summary>Gets only the original selected header owner, with unchanged Graph-read semantics.</summary>
        internal SourceRead Headers { get; }

        /// <summary>Gets the original Host-proof guard; native-only write-protection purposes have no Host read
        /// capability.</summary>
        internal MySqlGraphNativeProofGuard Guard => Headers.Guard;

        /// <summary>Gets the original native operation owner.</summary>
        internal MySqlGraphWriteProtection Owner => Headers.Owner;

        /// <summary>Gets the exact native frame.</summary>
        internal MySqlGraphMutationScope Frame => Headers.Frame;

        /// <summary>Gets the already admitted definition.</summary>
        internal GraphBinding Binding => Headers.Binding;

        /// <summary>Gets the actual dependent source that declares this endpoint.</summary>
        internal GraphSourceDescriptor Dependent { get; }

        /// <summary>Gets the exact declared endpoint and complete FK binding.</summary>
        internal GraphKeyDescriptor Endpoint { get; }

        /// <summary>Gets the canonical Host-principal source, independently of its Graph filter.</summary>
        internal GraphSourceDescriptor Source => Headers.Source;

        /// <summary>Gets the one original native graph operand.</summary>
        internal object GraphOperand => Headers.GraphOperand;

        /// <summary>Gets retained original proof observations without exposing writable baseline data.</summary>
        internal IReadOnlyList<Observation> Observations { get; }

        internal static async ValueTask<CanonicalPrincipalProof> BindAsync(
            MySqlGraphNativeProofGuard guard,
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor dependent,
            GraphKeyDescriptor endpoint,
            GraphSourceDescriptor principal,
            CancellationToken cancellationToken
        )
        {
            guard.RequireSourceBefore();
            owner.ValidateSourceGuard(guard._scope, guard);
            var definition = owner.Binding.Descriptor;

            if (definition.Sources.All(source => !ReferenceEquals(source, dependent))
                || definition.Sources.All(source => !ReferenceEquals(source, principal))
                || principal.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)
                || !(ReferenceEquals(dependent.SourceKey, endpoint)
                    || ReferenceEquals(dependent.TargetKey, endpoint)
                    || dependent.Roles.Any(role => ReferenceEquals(role.KeyBinding, endpoint)))
                || endpoint.PrincipalSourcePath != principal.Path
                || endpoint.PrincipalEntityName != principal.Metadata.Name
                || endpoint.DependentForeignKey.Count == 0
                || endpoint.DependentForeignKey.Count != endpoint.PrincipalKey.Count)
            {
                throw Invariant("A canonical principal proof requires its exact declared endpoint and Host source.");
            }

            if (guard._readingSourceBefore)
            {
                throw Invariant("Await the actual protected source observation before binding a principal purpose.");
            }

            guard._readingSourceBefore = true;

            try
            {
                SourceRead? headers = null;
                SourceRead? dependentHeaders = null;

                // WHY: Search captured source reads before creating canonical-principal proof headers.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < guard._sourceReads.Count; index++)
                {
                    var current = guard._sourceReads[index];

                    if (ReferenceEquals(current.Owner, owner)
                        && ReferenceEquals(current.Source, principal))
                    {
                        headers = current;
                    }

                    if (ReferenceEquals(current.Owner, owner)
                        && ReferenceEquals(current.Source, dependent))
                    {
                        dependentHeaders = current;
                    }
                }

                if (headers is null)
                {
                    throw Invariant("A canonical principal requires its already selected original proof headers.");
                }

                if (dependentHeaders is null
                    && definition.HostReadProofs.Any(proof =>
                        proof.SourcePaths.Contains(dependent.Path, StringComparer.Ordinal)
                        || ReferenceEquals(proof.OwnerSource, dependent)))
                {
                    throw Invariant("The canonical owner lost its declared original source-proof selection.");
                }

                var observations = new List<Observation>(
                    headers.Observations.Count
                    + (dependentHeaders?.Observations.Count ?? 0));

                var seen = new HashSet<Observation>(ReferenceEqualityComparer.Instance);
                Add(headers);

                if (dependentHeaders is not null)
                {
                    Add(dependentHeaders);
                }

                // WHY: Source coverage protects the unfiltered domain and selected canonical
                // writes. Borrow the original selection; this purpose must never capture another B.
                await guard
                    .RequirePredecessorsAsync(observations, cancellationToken)
                    .ConfigureAwait(false);

                guard.RequireSourceBefore();
                var result = new CanonicalPrincipalProof(headers, dependent, endpoint, observations.AsReadOnly());
                result.ValidateCurrent(guard._scope, principal);

                return result;

                void Add(
                    SourceRead read
                )
                {
                    read.ValidateOwner(owner);

                    // WHY: BindAsync appends read.Observations entries directly in their existing traversal order.
                    // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                    for (var index = 0; index < read.Observations.Count; index++)
                    {
                        var observation = read.Observations[index];

                        if (seen.Add(observation))
                        {
                            observations.Add(observation);
                        }
                    }
                }
            }
            finally
            {
                guard._readingSourceBefore = false;
            }
        }

        /// <summary>Rejects another owner or an expired original endpoint-purpose binding.</summary>
        internal void ValidateOwner(
            MySqlGraphWriteProtection owner
        )
        {
            Headers.ValidateOwner(owner);
            ValidateCurrent(owner.Frame, Source);
        }

        /// <summary>Validates the original proof union without asserting Graph membership.</summary>
        internal void ValidateCurrent(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor principal
        )
        {
            Guard.RequireSourceBefore();
            Headers.ValidateCurrent(frame, principal);

            if (Endpoint.PrincipalSourcePath != Source.Path
                || !(ReferenceEquals(Dependent.SourceKey, Endpoint)
                    || ReferenceEquals(Dependent.TargetKey, Endpoint)
                    || Dependent.Roles.Any(role => ReferenceEquals(role.KeyBinding, Endpoint))))
            {
                throw Invariant("The canonical principal proof lost its original endpoint declaration.");
            }
        }
    }

    /// <summary>Owns finite ordinary presence under an authentic Graph or canonical Host read purpose.</summary>
    internal sealed class SourceBeforePage : IDisposable
    {
        private readonly CanonicalPrincipalProof? _canonical;
        private readonly SourceRead _read;
        private MySqlGraphNativeProofGuard? _owner;
        private MySqlGraphHostDomainProtection.ParticipationPage? _page;

        private SourceBeforePage(
            MySqlGraphNativeProofGuard owner,
            SourceRead read,
            MySqlGraphHostDomainProtection.ParticipationPage page,
            CanonicalPrincipalProof? canonical
        )
        {
            _owner = owner;
            _read = read;
            _page = page;
            _canonical = canonical;
            owner._sourcePages.Add(this);
        }

        /// <summary>Gets the finite input-address count while this before-page remains active.</summary>
        internal int Count => Page.Count;

        private MySqlGraphHostDomainProtection.ParticipationPage Page
        {
            get
            {
                ObjectDisposedException.ThrowIf(_owner is null, this);
                _read.Guard.RequireSourceBefore();
                _read.ValidateCurrent(_read.Frame, _read.Source);
                _canonical?.ValidateCurrent(_read.Frame, _read.Source);

                return _page!;
            }
        }

        /// <summary>Releases the actual B page before allowing the source phase to seal.</summary>
        public void Dispose()
        {
            var owner = _owner;

            if (owner is null)
            {
                return;
            }

            _owner = null;
            var page = _page;
            _page = null;

            try
            {
                page?.Dispose();
            }
            finally
            {
                owner._sourcePages.Remove(this);
            }
        }

        /// <summary>Observes finite participation under the original header and native predecessors.</summary>
        internal static ValueTask<SourceBeforePage> ReadAsync(
            MySqlGraphNativeProofGuard guard,
            SourceRead read,
            IReadOnlyList<MySqlGraphHostDomainProtection.SourceAddress> addresses,
            CancellationToken cancellationToken
        ) => ReadCoreAsync(guard, read, addresses, null, cancellationToken);

        /// <summary>Uses the same real page owner for an exact canonical Host-principal purpose.</summary>
        internal static ValueTask<SourceBeforePage> ReadAsync(
            MySqlGraphNativeProofGuard guard,
            CanonicalPrincipalProof proof,
            IReadOnlyList<MySqlGraphHostDomainProtection.SourceAddress> addresses,
            CancellationToken cancellationToken
        ) => ReadCoreAsync(guard, proof.Headers, addresses, proof, cancellationToken);

        private static async ValueTask<SourceBeforePage> ReadCoreAsync(
            MySqlGraphNativeProofGuard guard,
            SourceRead read,
            IReadOnlyList<MySqlGraphHostDomainProtection.SourceAddress> addresses,
            CanonicalPrincipalProof? canonical,
            CancellationToken cancellationToken
        )
        {
            guard.RequireSourceBefore();
            read.ValidateCurrent(guard._scope, read.Source);
            canonical?.ValidateCurrent(guard._scope, read.Source);

            if (!ReferenceEquals(read.Guard, guard)
                || guard._readingSourceBefore)
            {
                throw Invariant("The source observation does not borrow this serialized protected before phase.");
            }

            guard._readingSourceBefore = true;
            MySqlGraphHostDomainProtection.ParticipationPage? page = null;
            SourceBeforePage? result = null;
            Exception? failure = null;
            var count = addresses.Count;
            var reserved = false;

            try
            {
                guard._scope.Execution.Retain(count);
                reserved = true;
                var captured = new MySqlGraphHostDomainProtection.SourceAddress[count];

                for (var index = 0; index < captured.Length; index++)
                {
                    guard._scope.Execution.Checkpoint(cancellationToken);
                    var address = addresses[index];

                    if (!ReferenceEquals(address.Source, read.Source))
                    {
                        throw Invariant("A before-membership page cannot substitute another declared source.");
                    }

                    captured[index] = address;
                }

                var observations = canonical?.Observations ?? read.Observations;
                await guard
                    .RequirePredecessorsAsync(observations, cancellationToken)
                    .ConfigureAwait(false);

                var protection = guard._protection
                    ?? throw Invariant("A before-membership page requires its actual captured protection.");

                page = canonical is null
                    ? await protection
                        .ObserveParticipationAsync(read, captured, cancellationToken)
                        .ConfigureAwait(false)
                    : await protection
                        .ObserveCanonicalPrincipalAsync(canonical, captured, cancellationToken)
                        .ConfigureAwait(false);

                if (page.Count != captured.Length)
                {
                    throw Invariant("A protected ordinary membership page changed its finite address count.");
                }

                await guard
                    .RequirePredecessorsAsync(observations, cancellationToken)
                    .ConfigureAwait(false);

                read.ValidateCurrent(guard._scope, read.Source);
                canonical?.ValidateCurrent(guard._scope, read.Source);
                result = new SourceBeforePage(guard, read, page, canonical);
                page = null;
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            if (page is not null)
            {
                try
                {
                    page.Dispose();
                }
                catch (Exception cleanup)
                {
                    failure = MySqlGraphMutationCleanup.Append(guard._scope.Boundary, failure, cleanup);
                }
            }

            if (reserved)
            {
                failure = MySqlGraphMutationCleanup.Release(
                    guard._scope.Boundary,
                    guard._scope.Execution,
                    count,
                    failure);
            }

            guard._readingSourceBefore = false;

            if (failure is not null
                && result is not null)
            {
                try
                {
                    result.Dispose();
                }
                catch (Exception cleanup)
                {
                    failure = MySqlGraphMutationCleanup.Append(guard._scope.Boundary, failure, cleanup);
                }
            }

            GraphReadCleanup.Throw(failure);

            return result ?? throw Invariant("The protected before-membership page was not published.");
        }

        /// <summary>Gets ordinary B participation for the input address at the same ordinal.</summary>
        internal bool Participates(
            int index
        ) => Page.Participates(index);
    }

    private enum Stage : byte
    {
        Created,
        Protecting,
        Protected,
        SourcesSealed,
        Verified,
        Completed,
        Compensated,
        Disposed,
    }
}
