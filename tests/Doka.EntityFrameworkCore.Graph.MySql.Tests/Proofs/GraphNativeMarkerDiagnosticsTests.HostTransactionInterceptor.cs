namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeMarkerDiagnosticsTests
{
    /// <summary>Counts the Host's own transaction starts.</summary>
    private sealed class HostTransactionInterceptor : DbTransactionInterceptor
    {
        internal int Started { get; private set; }

        public override ValueTask<DbTransaction> TransactionStartedAsync(
            DbConnection connection,
            TransactionEndEventData eventData,
            DbTransaction result,
            CancellationToken cancellationToken = default
        )
        {
            Started++;

            return ValueTask.FromResult(result);
        }
    }
}
