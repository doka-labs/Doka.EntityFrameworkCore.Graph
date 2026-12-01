namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphSessionLease
{
    /// <summary>Rejects overlap without queuing a second operation onto a mutable host work unit.</summary>
    private sealed class Lease
    {
        private readonly Lock _authorityGate = new();
        private MySqlGraphSessionLease? _activeSession;
        private MySqlGraphHostProofAuthority? _authority;
        private int _held;

        internal MySqlGraphHostProofAuthority? Authority => Volatile.Read(ref _authority);
        internal MySqlGraphSessionLease? ActiveSession => Volatile.Read(ref _activeSession);

        internal void BindActive(
            MySqlGraphSessionLease session
        )
        {
            var previous = Interlocked.CompareExchange(ref _activeSession, session, null);

            if (previous is not null
                && !ReferenceEquals(previous, session))
            {
                throw new InvalidOperationException("Another mutation owner is already bound to this native lease.");
            }
        }

        internal void ClearActive(
            MySqlGraphSessionLease session
        ) => Interlocked.CompareExchange(ref _activeSession, null, session);

        internal void PublishObservedAuthority(
            MySqlConnection connection,
            DbTransaction transaction,
            bool observedEfBirth
        )
        {
            MySqlGraphHostProofAuthority? previous;

            // WHY: Authority publication shares one private gate; consumers of the lease cannot
            // acquire it and accidentally participate in native transaction lock ordering.
            lock (_authorityGate)
            {
                previous = _authority;

                if (previous is not null
                    && ReferenceEquals(previous.Transaction, transaction))
                {
                    return;
                }

                Volatile.Write(
                    ref _authority,
                    new MySqlGraphHostProofAuthority(connection, transaction, observedEfBirth));
            }

            previous?.Retire();
        }

        internal void Acquire()
        {
            if (Interlocked.CompareExchange(ref _held, 1, 0) != 0)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.OverlappingOperation,
                    "Another graph operation owns this context or physical session.");
            }
        }

        internal void Release() => Volatile.Write(ref _held, 0);
    }
}
