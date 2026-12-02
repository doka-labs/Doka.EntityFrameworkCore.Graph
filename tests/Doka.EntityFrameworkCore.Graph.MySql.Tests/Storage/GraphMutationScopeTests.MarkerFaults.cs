namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationScopeTests
{
    /// <summary>Fails real EF markers while leaving the native host and subsequent cleanup available.</summary>
    private sealed class MarkerFaults : DbTransactionInterceptor
    {
        internal bool FailCreate { get; set; }
        internal bool FailRollback { get; set; }
        internal bool FailRelease { get; set; }
        internal bool FailAfterRelease { get; set; }
        internal Exception CreateFailure { get; } = new InvalidOperationException("Native marker creation failed.");
        internal Exception RollbackFailure { get; } = new InvalidOperationException("Native marker rollback failed.");
        internal Exception ReleaseFailure { get; } = new InvalidOperationException("Native marker release failed.");

        public override ValueTask<InterceptionResult> CreatingSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (FailCreate)
            {
                FailCreate = false;
                throw CreateFailure;
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult> RollingBackToSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (FailRollback)
            {
                FailRollback = false;
                throw RollbackFailure;
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult> ReleasingSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (FailRelease)
            {
                FailRelease = false;
                throw ReleaseFailure;
            }

            return ValueTask.FromResult(result);
        }

        public override Task ReleasedSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (FailAfterRelease)
            {
                FailAfterRelease = false;
                throw ReleaseFailure;
            }

            return Task.CompletedTask;
        }
    }
}
