namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphNativeProofGuard
{
    /// <summary>Correlates native proof-owner rows while their actual protected originals still exist.</summary>
    internal async Task PrepareRetirementsAsync(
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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    internal async Task VerifyAndRetireAsync(
        IReadOnlyList<Observation> advancing,
        CancellationToken cancellationToken
    )
    {
        Validate();

        if (_stage is not Stage.SourcesSealed)
        {
            throw Invariant("Retirement requires sealed actual before-source observations.");
        }

        var required = RequiredProgress(advancing);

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

            RequireSurvivingSuccessor(actualRetired, required.Contains(progress), version, incarnation);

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

    private HashSet<MySqlGraphHostProofAuthority.ProofProgress> RequiredProgress(
        IReadOnlyList<Observation> advancing
    )
    {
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

        return required;
    }

    private static void RequireSurvivingSuccessor(
        int retired,
        bool advancing,
        MySqlGraphHostProofStore.CurrentComparison version,
        MySqlGraphHostProofStore.CurrentComparison incarnation
    )
    {
        if (((retired & 1) == 0
                && (advancing
                    ? version.Matches
                    : !version.Matches))
            || ((retired & 2) == 0 && !incarnation.Matches))
        {
            throw Invariant("A surviving component failed its actual lifecycle successor requirement.");
        }
    }
}
