namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostProofTransactionObserver
{
    /// <summary>Resolves the actual scoped owner at the final ordinary callback, without retaining a context.</summary>
    private sealed class Bridge : DbTransactionInterceptor
    {
        internal static readonly Bridge Instance = new();

        private static MySqlGraphHostProofTransactionObserver? Resolve(
            DbContext? context
        ) => context?.GetService<MySqlGraphHostProofTransactionObserver>();

        /// <inheritdoc />
        public override InterceptionResult<DbTransaction> TransactionStarting(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result
        ) => Resolve(eventData.Context)
                ?.TransactionStarting(connection, eventData, result)
            ?? result;

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default
        ) => Resolve(eventData.Context)
                ?.TransactionStartingAsync(connection, eventData, result, cancellationToken)
            ?? ValueTask.FromResult(result);

        /// <inheritdoc />
        public override DbTransaction TransactionStarted(
            DbConnection connection,
            TransactionEndEventData eventData,
            DbTransaction result
        ) => Resolve(eventData.Context)
                ?.TransactionStarted(connection, eventData, result)
            ?? result;

        /// <inheritdoc />
        public override ValueTask<DbTransaction> TransactionStartedAsync(
            DbConnection connection,
            TransactionEndEventData eventData,
            DbTransaction result,
            CancellationToken cancellationToken = default
        ) => Resolve(eventData.Context)
                ?.TransactionStartedAsync(connection, eventData, result, cancellationToken)
            ?? ValueTask.FromResult(result);

        /// <inheritdoc />
        public override DbTransaction TransactionUsed(
            DbConnection connection,
            TransactionEventData eventData,
            DbTransaction result
        ) => Resolve(eventData.Context)
                ?.TransactionUsed(connection, eventData, result)
            ?? result;

        /// <inheritdoc />
        public override ValueTask<DbTransaction> TransactionUsedAsync(
            DbConnection connection,
            TransactionEventData eventData,
            DbTransaction result,
            CancellationToken cancellationToken = default
        ) => Resolve(eventData.Context)
                ?.TransactionUsedAsync(connection, eventData, result, cancellationToken)
            ?? ValueTask.FromResult(result);

        /// <inheritdoc />
        public override InterceptionResult TransactionCommitting(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        )
        {
            if (Resolve(eventData.Context) is { } observer)
            {
                return observer.TransactionCommitting(transaction, eventData, result);
            }

            if (transaction.Connection is { } connection)
            {
                MySqlGraphSessionLease
                    .PeekAuthority(connection)
                    ?.BeforeCompletion(transaction);
            }

            return result;
        }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => ValueTask.FromResult(TransactionCommitting(transaction, eventData, result));

        /// <inheritdoc />
        public override InterceptionResult TransactionRollingBack(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        )
        {
            if (Resolve(eventData.Context) is { } observer)
            {
                return observer.TransactionRollingBack(transaction, eventData, result);
            }

            if (transaction.Connection is { } connection)
            {
                MySqlGraphSessionLease
                    .PeekAuthority(connection)
                    ?.BeforeCompletion(transaction);
            }

            return result;
        }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult> TransactionRollingBackAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => ValueTask.FromResult(TransactionRollingBack(transaction, eventData, result));

        /// <inheritdoc />
        public override void TransactionCommitted(
            DbTransaction transaction,
            TransactionEndEventData eventData
        ) => Resolve(eventData.Context)
            ?.TransactionCommitted(transaction, eventData);

        /// <inheritdoc />
        public override Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default
        ) => Resolve(eventData.Context)
                ?.TransactionCommittedAsync(transaction, eventData, cancellationToken)
            ?? Task.CompletedTask;

        /// <inheritdoc />
        public override void TransactionRolledBack(
            DbTransaction transaction,
            TransactionEndEventData eventData
        ) => Resolve(eventData.Context)
            ?.TransactionRolledBack(transaction, eventData);

        /// <inheritdoc />
        public override Task TransactionRolledBackAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default
        ) => Resolve(eventData.Context)
                ?.TransactionRolledBackAsync(transaction, eventData, cancellationToken)
            ?? Task.CompletedTask;

        /// <inheritdoc />
        public override InterceptionResult RollingBackToSavepoint(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result
        ) => Resolve(eventData.Context)
                ?.RollingBackToSavepoint(transaction, eventData, result)
            ?? result;

        /// <inheritdoc />
        public override ValueTask<InterceptionResult> RollingBackToSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        ) => Resolve(eventData.Context)
                ?.RollingBackToSavepointAsync(transaction, eventData, result, cancellationToken)
            ?? ValueTask.FromResult(result);

        /// <inheritdoc />
        public override void TransactionFailed(
            DbTransaction transaction,
            TransactionErrorEventData eventData
        ) => Resolve(eventData.Context)
            ?.TransactionFailed(transaction, eventData);

        /// <inheritdoc />
        public override Task TransactionFailedAsync(
            DbTransaction transaction,
            TransactionErrorEventData eventData,
            CancellationToken cancellationToken = default
        ) => Resolve(eventData.Context)
                ?.TransactionFailedAsync(transaction, eventData, cancellationToken)
            ?? Task.CompletedTask;
    }
}
