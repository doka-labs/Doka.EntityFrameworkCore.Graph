namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Owns one mutation's native baseline comparisons, lifetime checks and verified successor values.</summary>
/// <remarks>
/// Callers still own actual original/derived effect verification. Selecting an advancing observation
/// adds a mandatory native successor check; it neither grants mutation permission nor generates stamps.
/// </remarks>
internal sealed partial class MySqlGraphNativeProofGuard : IDisposable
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
    internal async Task ValidateCapturedProofsAsync(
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

    private async Task RequirePredecessorsAsync<TObservations>(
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
