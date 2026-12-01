namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class SharedTableReadBasisTests
{
    private sealed class SourceFault : DbCommandInterceptor
    {
        private readonly CancellationTokenSource _interrupted;
        private readonly string _stage;

        public SourceFault(
            string stage,
            CancellationTokenSource interrupted
        )
        {
            _stage = stage;
            _interrupted = interrupted;
        }

        internal bool Armed { get; set; }
        internal bool Reached { get; private set; }
        internal Exception Failure { get; } = new IOException("The actual shared source stage failed.");

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && _stage is "dispatch"
                && IsSource(command, eventData.CommandSource))
            {
                Reached = true;

                throw Failure;
            }

            return ValueTask.FromResult(result);
        }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Armed
                || !IsSource(command, eventData.CommandSource))
            {
                return ValueTask.FromResult(result);
            }

            Reached = true;

            if (_stage is "cancel")
            {
                _interrupted.Cancel();
            }

            return ValueTask.FromResult(
                _stage is "dispose"
                    ? new DisposeFailure(result, Failure)
                    : result);
        }

        private static bool IsSource(
            DbCommand command,
            CommandSource source
        ) => source is CommandSource.LinqQuery
            && command.CommandText.Contains("SharedRows", StringComparison.Ordinal);
    }
}
