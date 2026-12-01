namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeStageDomainTests
{
    private sealed class StageFault
        : DbCommandInterceptor
    {
        private readonly CancellationTokenSource _cancellation;
        private readonly Exception _cleanup;
        private readonly string _mode;

        public StageFault(
            string mode,
            CancellationTokenSource cancellation,
            Exception cleanup
        )
        {
            _mode = mode;
            _cancellation = cancellation;
            _cleanup = cleanup;
        }

        internal bool Armed { get; set; }
        internal bool Entered { get; private set; }
        internal Action? DisposeSource { get; set; }

        private bool Matches(
            DbCommand command
        ) => Armed
            && command.CommandText.StartsWith("SHOW FULL COLUMNS FROM ", StringComparison.Ordinal);

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (Matches(result)
                && _mode is "rewrite")
            {
                Entered = true;
                result.CommandText += " WHERE Field='missing'";
            }

            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Matches(command)
                && _mode is "suppressed")
            {
                Entered = true;

                return ValueTask.FromResult(
                    InterceptionResult<DbDataReader>.SuppressWithResult(
                        new DataTable().CreateDataReader()));
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Matches(command))
            {
                return ValueTask.FromResult(result);
            }

            Entered = true;
            if (_mode is "dispose-source")
            {
                DisposeSource?.Invoke();
            }

            if (_mode is "cancel")
            {
                _cancellation.Cancel();
            }

            return ValueTask.FromResult(
                _mode is "wrapped" or "cleanup"
                    ? new ForgedMetadataReader(
                        result,
                        _mode is "cleanup"
                            ? _cleanup
                            : null)
                    : result);
        }
    }
}
