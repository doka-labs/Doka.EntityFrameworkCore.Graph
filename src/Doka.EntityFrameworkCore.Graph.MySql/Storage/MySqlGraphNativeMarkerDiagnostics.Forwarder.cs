namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphNativeMarkerDiagnostics
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Delegates every transaction method; only the actual marker callbacks collect evidence.</summary>
    private sealed partial class Forwarder : DbTransactionInterceptor
    {
        private readonly MarkerCall _call;

        private readonly IDbTransactionInterceptor _inner;

        public Forwarder(
            IDbTransactionInterceptor? inner,
            MarkerCall call
        )
        {
            _call = call;
            _inner = inner ?? Empty.Instance;
        }

        /// <inheritdoc />
        public override InterceptionResult<DbTransaction> TransactionStarting(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result
        ) => _inner.TransactionStarting(connection, eventData, result);

        /// <inheritdoc />
        public override DbTransaction TransactionStarted(
            DbConnection connection,
            TransactionEndEventData eventData,
            DbTransaction result
        ) => _inner.TransactionStarted(connection, eventData, result);

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default
        ) => _inner.TransactionStartingAsync(connection, eventData, result, cancellationToken);

        /// <inheritdoc />
        public override ValueTask<DbTransaction> TransactionStartedAsync(
            DbConnection connection,
            TransactionEndEventData eventData,
            DbTransaction result,
            CancellationToken cancellationToken = default
        ) => _inner.TransactionStartedAsync(connection, eventData, result, cancellationToken);

        /// <inheritdoc />
        public override DbTransaction TransactionUsed(
            DbConnection connection,
            TransactionEventData eventData,
            DbTransaction result
        ) => _inner.TransactionUsed(connection, eventData, result);

        /// <inheritdoc />
        public override ValueTask<DbTransaction> TransactionUsedAsync(
            DbConnection connection,
            TransactionEventData eventData,
            DbTransaction result,
            CancellationToken cancellationToken = default
        ) => _inner.TransactionUsedAsync(connection, eventData, result, cancellationToken);

        /// <inheritdoc />
        public override InterceptionResult TransactionCommitting(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        ) => _inner.TransactionCommitting(transaction, eventData, result);

        /// <inheritdoc />
        public override void TransactionCommitted(
            DbTransaction transaction,
            TransactionEndEventData eventData
        ) => _inner.TransactionCommitted(transaction, eventData);

        /// <inheritdoc />
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => _inner.TransactionCommittingAsync(transaction, eventData, result, cancellationToken);

        /// <inheritdoc />
        public override Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default
        ) => _inner.TransactionCommittedAsync(transaction, eventData, cancellationToken);

        /// <inheritdoc />
        public override InterceptionResult TransactionRollingBack(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        ) => _inner.TransactionRollingBack(transaction, eventData, result);

        /// <inheritdoc />
        public override void TransactionRolledBack(
            DbTransaction transaction,
            TransactionEndEventData eventData
        ) => _inner.TransactionRolledBack(transaction, eventData);

        /// <inheritdoc />
        public override ValueTask<InterceptionResult> TransactionRollingBackAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => _inner.TransactionRollingBackAsync(transaction, eventData, result, cancellationToken);

        /// <inheritdoc />
        public override Task TransactionRolledBackAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default
        ) => _inner.TransactionRolledBackAsync(transaction, eventData, cancellationToken);

        /// <inheritdoc />
        public override void TransactionFailed(
            DbTransaction transaction,
            TransactionErrorEventData eventData
        ) => _inner.TransactionFailed(transaction, eventData);

        /// <inheritdoc />
        public override Task TransactionFailedAsync(
            DbTransaction transaction,
            TransactionErrorEventData eventData,
            CancellationToken cancellationToken = default
        ) => _inner.TransactionFailedAsync(transaction, eventData, cancellationToken);

        private static async ValueTask<InterceptionResult> BeforeAsync(
            ValueTask<InterceptionResult> pending,
            MarkerCall.Callback observation
        )
        {
            // WHY: The issued savepoint callback and its before-receipt must settle together; cancellation cannot
            // detach
            // the native marker acknowledgement.

            using (observation)
            {
                var result = await pending.ConfigureAwait(false);
                observation.CompleteBefore(result.IsSuppressed);

                return result;
            }
        }

        private static async Task AfterAsync(
            Task pending,
            MarkerCall.Callback observation
        )
        {
            // WHY: The callback may acknowledge a completed native marker; retire its after-receipt even when forward
            // cancellation has arrived.

            using (observation)
            {
                await pending.ConfigureAwait(false);
                observation.CompleteAfter();
            }
        }

        private sealed class Empty : DbTransactionInterceptor
        {
            internal static readonly Empty Instance = new();
        }
    }
}
