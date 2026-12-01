namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeOwnerInputDomainTests
{
    private sealed class MetadataFault
        : DbCommandInterceptor
    {
        private readonly Exception _cleanup;
        private readonly string _mode;
        private readonly CancellationTokenSource _operation;

        public MetadataFault(
            string mode,
            CancellationTokenSource operation,
            Exception cleanup
        )
        {
            _mode = mode;
            _operation = operation;
            _cleanup = cleanup;
        }

        internal bool Armed { get; set; }
        internal bool Entered { get; private set; }
        internal Action? DisposeInput { get; set; }
        internal Action? DisposeColumns { get; set; }

        private bool Matches(
            DbCommand command
        ) => Armed
            && (command.CommandText.StartsWith("SHOW FULL COLUMNS FROM ", StringComparison.Ordinal)
                || command.CommandText.Contains(
                    "INNER JOIN information_schema.COLUMNS AS c ",
                    StringComparison.Ordinal));

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (Matches(result)
                && _mode == "rewrite")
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
                && _mode == "suppressed")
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
            if (_mode == "cancel")
            {
                _operation.Cancel();
            }

            if (_mode == "dispose-input")
            {
                DisposeInput?.Invoke();
            }

            if (_mode == "dispose-columns")
            {
                DisposeColumns?.Invoke();
            }

            return ValueTask.FromResult(
                _mode is "wrapped" or "cleanup"
                    ? new ForgedReader(
                        result,
                        _mode == "cleanup"
                            ? _cleanup
                            : null)
                    : result);
        }
    }
}
