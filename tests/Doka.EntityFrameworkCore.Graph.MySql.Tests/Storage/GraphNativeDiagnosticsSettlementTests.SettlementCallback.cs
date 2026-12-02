namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeDiagnosticsSettlementTests
{
    private sealed class SettlementCallback : DbCommandInterceptor
    {
        private readonly string _mode;
        private readonly string _outcome;

        internal SettlementCallback(
            string mode,
            string outcome
        )
        {
            _mode = mode;
            _outcome = outcome;
        }

        internal bool Armed { get; set; }
        internal int Calls { get; private set; }
        internal CancellationToken ReceivedToken { get; private set; }
        internal DbDataReader? Reader { get; init; }
        internal DbCommand? Replacement { get; init; }
        internal IOException Primary { get; } = new("The original Host callback failed.");
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        ) => Armed && Replacement is { } replacement
            ? replacement
            : result;

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result
        ) => Armed
            ? Complete(command, result)
            : result;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Armed)
            {
                cancellationToken.ThrowIfCancellationRequested();

                return result;
            }

            ReceivedToken = cancellationToken;
            Entered.TrySetResult();

            if (_mode is "pending")
            {
                // WHY: This adverse callback deliberately returns after cancellation. The
                // already issued result must drain so its reader cannot be lost by the adapter.
                await Release.Task;
            }

            return Complete(command, result);
        }

        private InterceptionResult<DbDataReader> Complete(
            DbCommand command,
            InterceptionResult<DbDataReader> result
        )
        {
            Calls++;

            if (_outcome is "failure")
            {
                throw Primary;
            }

            if (_outcome is "rewrite")
            {
                command.CommandText = "SELECT 2";
            }

            return Reader is { } reader
                ? InterceptionResult<DbDataReader>.SuppressWithResult(reader)
                : result;
        }
    }
}
