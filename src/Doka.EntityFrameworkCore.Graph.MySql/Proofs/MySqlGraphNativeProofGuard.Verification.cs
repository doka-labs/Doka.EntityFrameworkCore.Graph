namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphNativeProofGuard
{
    /// <summary>Verifies every native successor after the caller's actual effect readback has succeeded.</summary>
    /// <param name="advancing">Actual affected observations whose mapped proof must advance.</param>
    /// <param name="cancellationToken">Cancels forward native verification.</param>
    internal Task VerifyAndAdvanceAsync(
        IReadOnlyList<Observation> advancing,
        CancellationToken cancellationToken
    ) => VerifyAsync(advancing, requireUnchanged: false, cancellationToken);

    /// <summary>Verifies a real protected no-op that executed no original Host source statement.</summary>
    internal Task VerifyUnchangedAsync(
        CancellationToken cancellationToken
    ) => VerifyAsync(Array.Empty<Observation>(), requireUnchanged: true, cancellationToken);

    private async Task VerifyAsync(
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

    private async Task VerifyProgressAsync(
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
}
