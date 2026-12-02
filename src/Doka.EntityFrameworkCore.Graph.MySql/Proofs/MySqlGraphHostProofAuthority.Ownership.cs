namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostProofAuthority
{
    /// <summary>Owns a rental-local opaque membership; disposing one handle never detaches another rental.</summary>
    internal sealed class Participation : IDisposable
    {
        private MySqlGraphHostProofAuthority? _owner;

        // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
        internal Participation(
            MySqlGraphHostProofAuthority owner,
            object key,
            GraphContextRental rental
        )
        {
            _owner = owner;
            Key = key;
            Rental = rental;
        }

        // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
        internal object Key { get; }
        internal GraphContextRental Rental { get; }

        /// <summary>Detaches this exact opaque membership once.</summary>
        public void Dispose() => Interlocked
            .Exchange(ref _owner, null)
            ?.Leave(Key);

        /// <summary>Validates only the actual rental membership and native epoch.</summary>
        internal void Validate()
        {
            var owner = _owner ?? throw new ObjectDisposedException(nameof(Participation));
            Rental.Validate();
            owner.RequireNative(owner._connection, owner.Transaction);

            lock (owner._gate)
            {
                owner.RequireCurrent();

                if (owner._participants?.Contains(Key) is not true)
                {
                    throw Invalid("This native rental participation has ended.");
                }
            }
        }
    }

    /// <summary>Observes the lifetime of one already owned mutation frame.</summary>
    internal sealed class FrameRegistration : IDisposable
    {
        private MySqlGraphHostProofAuthority? _owner;

        internal FrameRegistration(
            MySqlGraphHostProofAuthority owner,
            MySqlGraphMutationScope scope
        )
        {
            _owner = owner;
            Scope = scope;
        }

        internal MySqlGraphMutationScope Scope { get; }
        internal Exception? Rejection { get; set; }
        internal int MarkerDepth { get; set; }
        internal long MarkerVersion { get; private set; }
        internal int GraphDispatchDepth { get; set; }
        internal long GraphDispatchVersion { get; set; }
        internal bool GraphDispatchCleanup { get; set; }
        internal Guid GraphCommandId { get; set; }
        internal DbCommand? GraphCommand { get; set; }

        /// <summary>Ends only this exact frame after its native gates have been released.</summary>
        public void Dispose() => Interlocked
            .Exchange(ref _owner, null)
            ?.LeaveFrame(this);

        /// <summary>Checks the exact live epoch and existing frame before forward work.</summary>
        internal void Validate() => (_owner ?? throw new ObjectDisposedException(nameof(FrameRegistration)))
            .Validate(this);

        /// <summary>Lends the existing frame to an admitted rental while retaining its physical gate.</summary>
        internal EfLoan BeginEfChild(
            Participation participant
        ) => (_owner ?? throw new ObjectDisposedException(nameof(FrameRegistration))).BeginEfChild(this, participant);

        /// <summary>Marks an actual Graph-owned EF savepoint invocation, without guessing its SQL text.</summary>
        internal MarkerObservation ObserveMarker()
        {
            var owner = _owner ?? throw new ObjectDisposedException(nameof(FrameRegistration));

            lock (owner._gate)
            {
                if (!ReferenceEquals(owner._frame, this))
                {
                    throw Invalid("A different frame cannot observe this Graph-owned marker.");
                }

                if (MarkerDepth != 0)
                {
                    throw Invalid("Await the original Graph marker before beginning another marker invocation.");
                }

                MarkerVersion = checked(MarkerVersion + 1);
                MarkerDepth = 1;
            }

            return new MarkerObservation(owner, this, MarkerVersion);
        }
    }

    /// <summary>Owns one explicit EF child loan and, when needed, its separate context gate.</summary>
    internal sealed class EfLoan : IDisposable
    {
        private readonly IDisposable? _contextGate;
        private MySqlGraphHostProofAuthority? _owner;

        // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
        internal EfLoan(
            MySqlGraphHostProofAuthority owner,
            object participantKey,
            IDisposable? contextGate
        )
        {
            _owner = owner;
            ParticipantKey = participantKey;
            _contextGate = contextGate;
        }

        // WHY: This is an identity token of an owner whose type differs per caller; it is only compared by reference.
        internal object ParticipantKey { get; }

        /// <summary>Ends the exact loan once; a stale handle cannot release a later loan's rental gate.</summary>
        public void Dispose()
        {
            var owner = Interlocked.Exchange(ref _owner, null);

            if (owner is null)
            {
                return;
            }

            owner.EndEfChild(this);
            _contextGate?.Dispose();
        }
    }
}
