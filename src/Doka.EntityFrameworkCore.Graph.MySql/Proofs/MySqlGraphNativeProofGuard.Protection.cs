namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphNativeProofGuard
{
    /// <summary>Captures the actual native failure profile before any applicability protection read.</summary>
    internal async Task PrepareNativeAsync(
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
        GraphSourceKey typedOwnerModel,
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
    internal Task ProtectAsync(
        IReadOnlyList<MySqlGraphHostDomainProtection.DomainRequest> requests,
        CancellationToken cancellationToken
    ) => ProtectAsync(
        requests,
        Array.Empty<MySqlGraphFeatureProtection.DomainResolution>(),
        Array.Empty<MySqlGraphHostDomainProtection.OwnerAbsence>(),
        cancellationToken);

    /// <summary>Borrows protected missing-owner candidates without creating baseline or journal observations.</summary>
    internal async Task ProtectAsync(
        IReadOnlyList<MySqlGraphHostDomainProtection.DomainRequest> requests,
        IReadOnlyList<MySqlGraphFeatureProtection.DomainResolution> domainResolutions,
        IReadOnlyList<MySqlGraphHostDomainProtection.OwnerAbsence> ownerAbsences,
        CancellationToken cancellationToken
    )
    {
        BeginProtection(requests.Count, domainResolutions, ownerAbsences);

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

            var progress = await ObserveAsync(request, version, incarnation, cancellationToken)
                .ConfigureAwait(false);

            _observations.Add(new Observation(request, progress, witness));
        }

        // WHY: Recheck the owner-held array on each iteration; disposal clears and replaces this proof state.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _domainResolutions.Length; index++)
        {
            var resolution = _domainResolutions[index];

            foreach (var domain in resolution.Domains)
            {
                _ = await SelectSourceObservationsAsync(
                        resolution.Binding,
                        resolution.Source,
                        domain,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        _scope.Validate(cancellationToken);
        _stage = Stage.Protected;
    }

    /// <summary>Validates the same real protection before lending its caller-owned persistence step.</summary>
    private void BeginProtection(

        // WHY: Protection needs at least one request, domain resolution or owner absence to protect.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
        int requests,
        IReadOnlyList<MySqlGraphFeatureProtection.DomainResolution> domainResolutions,
        IReadOnlyList<MySqlGraphHostDomainProtection.OwnerAbsence> ownerAbsences
    )
    {
        ObjectDisposedException.ThrowIf(_stage is Stage.Disposed, this);

        if (_stage is not Stage.Created
            || (requests == 0 && domainResolutions.Count == 0 && ownerAbsences.Count == 0))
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
    }
}
