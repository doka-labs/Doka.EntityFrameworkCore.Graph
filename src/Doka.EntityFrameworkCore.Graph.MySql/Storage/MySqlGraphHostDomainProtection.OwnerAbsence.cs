namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostDomainProtection
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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
        internal async Task RequireAbsentAsync(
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
