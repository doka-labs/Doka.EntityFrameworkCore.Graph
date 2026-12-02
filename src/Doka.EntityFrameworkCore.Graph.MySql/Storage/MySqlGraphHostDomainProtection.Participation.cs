namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Reads bounded membership pages under the actual protected Host proof domain union.</summary>
internal sealed partial class MySqlGraphHostDomainProtection
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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
                var request = captured.Request;
                var (union, anchors) = read is null
                    ? (null, null)
                    : SourceHeaders(owner, read, canonical);

                var selected = SelectAddresses(request, read, canonical, union, addresses);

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

        /// <summary>Validates the source read's original headers and anchors one snapshot per header.</summary>
        private static (DomainWitness[]? Union, SnapshotAnchor[]? Anchors) SourceHeaders(
            MySqlGraphHostDomainProtection owner,
            MySqlGraphNativeProofGuard.SourceRead read,
            MySqlGraphNativeProofGuard.CanonicalPrincipalProof? canonical
        )
        {
            var observations = canonical?.Observations ?? read.Observations;
            var union = new DomainWitness[observations.Count];
            var anchors = new SnapshotAnchor[union.Length];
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
                if (union.All(baseline => !Covers(baseline.Request.Proof, chain[level])))
                {
                    throw Invariant("An auxiliary source cannot inherit its parent's explicit proof coverage.");
                }
            }

            return (union, anchors);
        }

        /// <summary>Requires every address to stay inside the proof's source closure and complete locator.</summary>
        private static SourceAddress[] SelectAddresses(
            DomainRequest request,
            MySqlGraphNativeProofGuard.SourceRead? read,
            MySqlGraphNativeProofGuard.CanonicalPrincipalProof? canonical,
            DomainWitness[]? union,
            IReadOnlyList<SourceAddress> addresses
        )
        {
            var selected = new SourceAddress[addresses.Count];

            for (var index = 0; index < selected.Length; index++)
            {
                var address = addresses[index];
                ArgumentNullException.ThrowIfNull(address);
                var covered = union?.Any(baseline => Covers(baseline.Request.Proof, address.Source))
                    ?? Covers(request.Proof, address.Source);

                if (request.Binding.Descriptor.Sources.All(source => !ReferenceEquals(source, address.Source))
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

            return selected;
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
}
