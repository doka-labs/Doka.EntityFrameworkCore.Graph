namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphNativeProofGuard
{
    private async ValueTask<IReadOnlyList<Observation>> SelectSourceObservationsAsync(
        GraphBinding binding,
        GraphSourceDescriptor source,
        GraphInstanceKey graphOperand,
        CancellationToken cancellationToken
    )
    {
        List<Observation> selected = [];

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

            if (SameCandidate(
                candidate,
                currentVersion,
                currentIncarnation,
                sameVersionOwner,
                sameIncarnationOwner))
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
            currentIncarnation);
    }

    /// <summary>Rejects an unusable candidate owner and reports whether it holds both current proof columns.</summary>
    private static bool SameCandidate(
        MySqlGraphHostProofAuthority.ProofProgress candidate,
        MySqlGraphHostProofStore.CurrentComponent currentVersion,
        MySqlGraphHostProofStore.CurrentComponent currentIncarnation,
        bool sameVersionOwner,
        bool sameIncarnationOwner
    )
    {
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

        return sameVersionOwner
            && sameIncarnationOwner
            && SameColumn(
                candidate.VersionProperty,
                candidate.VersionOwner,
                currentVersion.Property,
                currentVersion.Owner)
            && SameColumn(
                candidate.IncarnationProperty,
                candidate.IncarnationOwner,
                currentIncarnation.Property,
                currentIncarnation.Owner);
    }

    private static bool SameColumn(
        IProperty first,
        MySqlGraphHostProofStore.OwnerAddress firstOwner,
        IProperty second,
        MySqlGraphHostProofStore.OwnerAddress secondOwner
    ) => first.GetColumnName(firstOwner.Store) == second.GetColumnName(secondOwner.Store);
}
