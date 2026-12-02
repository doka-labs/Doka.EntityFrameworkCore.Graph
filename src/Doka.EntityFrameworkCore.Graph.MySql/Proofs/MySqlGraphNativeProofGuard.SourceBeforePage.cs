namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphNativeProofGuard
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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
            BeginRead(guard, read, canonical);
            MySqlGraphHostDomainProtection.ParticipationPage? page = null;
            SourceBeforePage? result = null;
            Exception? failure = null;
            var count = addresses.Count;
            var reserved = false;

            try
            {
                guard._scope.Execution.Retain(count);
                reserved = true;
                var captured = CaptureAddresses(guard, read, addresses, cancellationToken);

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

            EndRead(guard, page, reserved, count, result, failure);

            return result ?? throw Invariant("The protected before-membership page was not published.");
        }

        private static void BeginRead(
            MySqlGraphNativeProofGuard guard,
            SourceRead read,
            CanonicalPrincipalProof? canonical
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
        }

        private static MySqlGraphHostDomainProtection.SourceAddress[] CaptureAddresses(
            MySqlGraphNativeProofGuard guard,
            SourceRead read,
            IReadOnlyList<MySqlGraphHostDomainProtection.SourceAddress> addresses,
            CancellationToken cancellationToken
        )
        {
            var count = addresses.Count;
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

            return captured;
        }

        /// <summary>Releases an unpublished page and the address reservation, then ends the serialized read.</summary>
        private static void EndRead(
            MySqlGraphNativeProofGuard guard,
            MySqlGraphHostDomainProtection.ParticipationPage? page,
            bool reserved,
            int count,
            SourceBeforePage? result,
            Exception? failure
        )
        {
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
        }

        /// <summary>Gets ordinary B participation for the input address at the same ordinal.</summary>
        internal bool Participates(
            int index
        ) => Page.Participates(index);
    }
}
