namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphNativeMarkerDiagnostics
{
    /// <summary>Owns final aggregate evidence for exactly one synchronous or asynchronous marker call.</summary>
    internal sealed class MarkerCall : IDisposable
    {
        private readonly MySqlGraphNativeMarkerAction _action;
        private readonly MySqlGraphNativeMarkerDiagnostics _owner;
        private readonly MySqlGraphMutationScope _scope;
        private readonly DbTransaction _transaction;
        private readonly Guid _transactionId;
        private bool _beforeCompleted;
        private bool _callbackActive;
        private bool _completed;
        private bool _disposed;
        private bool _failed;
        private bool _suppressed;

        internal MarkerCall(
            MySqlGraphNativeMarkerDiagnostics owner,
            MySqlGraphMutationScope scope,
            MySqlGraphNativeMarkerAction action
        )
        {
            _owner = owner;
            _scope = scope;
            _action = action;
            _transaction = scope.Lease.NativeTransaction
                ?? throw Invariant("A native marker requires its existing actual transaction.");

            _transactionId = scope.Lease.Connection.CurrentTransaction?.TransactionId
                ?? throw Invariant("The original marker transaction wrapper is unavailable.");
        }

        /// <summary>Ends only this original marker loan; failed evidence can never be reused.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Interlocked.CompareExchange(ref _owner._call, null, this);
        }

        internal Callback Before(
            MySqlGraphNativeMarkerAction action,
            DbTransaction transaction,
            TransactionEventData eventData,
            bool after
        )
        {
            if (_disposed
                || _failed
                || _callbackActive
                || action != _action
                || !ReferenceEquals(transaction, _transaction)
                || eventData.TransactionId != _transactionId
                || (after && (!_beforeCompleted || _suppressed))
                || (!after && _beforeCompleted))
            {
                _failed = true;

                return default;
            }

            _callbackActive = true;

            return new Callback(this, after);
        }

        private void Complete(
            bool after,
            bool suppressed
        )
        {
            if (!_callbackActive
                || _failed
                || _disposed)
            {
                return;
            }

            _scope.Lease.ValidateNativeTransaction();

            if (after)
            {
                _completed = _beforeCompleted && !_suppressed;
            }
            else
            {
                _suppressed = suppressed;
                _beforeCompleted = true;
            }
        }

        /// <summary>Requires actual nonsuppressed completion after every original callback succeeded.</summary>
        internal void RequireCompleted()
        {
            _scope.Lease.ValidateNativeTransaction();

            if (_disposed
                || _failed
                || _callbackActive
                || !_beforeCompleted
                || _suppressed
                || !_completed)
            {
                throw Invariant("The actual native marker did not complete through its final Host aggregate.");
            }
        }

        /// <summary>Tracks the actual Host callback lifetime, including suspended work.</summary>
        internal readonly struct Callback : IDisposable
        {
            private readonly MarkerCall? _owner;
            private readonly bool _after;

            public Callback(
                MarkerCall? owner,
                bool after
            )
            {
                _owner = owner;
                _after = after;
            }

            internal void CompleteBefore(
                bool suppressed
            )
            {
                if (!_after)
                {
                    _owner?.Complete(false, suppressed);
                }
            }

            internal void CompleteAfter()
            {
                if (_after)
                {
                    _owner?.Complete(true, false);
                }
            }

            /// <inheritdoc />
            public void Dispose()
            {
                if (_owner is not null)
                {
                    _owner._callbackActive = false;
                }
            }
        }
    }
}
