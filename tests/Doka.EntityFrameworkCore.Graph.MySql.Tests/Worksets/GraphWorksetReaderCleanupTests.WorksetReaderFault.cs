namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWorksetReaderCleanupTests
{
    /// <summary>Arms only after setup and wraps the real reader produced by the selected productive command.</summary>
    private sealed class WorksetReaderFault
        : DbCommandInterceptor
    {
        private readonly Exception _cleanup;
        private readonly bool _empty;
        private readonly Exception? _primary;
        private readonly string _stage;

        public WorksetReaderFault(
            string stage,
            Exception? primary,
            Exception cleanup,
            bool empty
        )
        {
            _stage = stage;
            _primary = primary;
            _cleanup = cleanup;
            _empty = empty;
        }

        internal bool Armed { get; set; }
        internal bool FailDrops { get; set; }
        internal WorksetFaultReader? Reader { get; private set; }
        internal Exception DropFailure { get; } = new InvalidOperationException("Independent temporary DROP failure.");

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            var selected = _stage switch
            {
                "indexes" => command.CommandText.StartsWith(
                    "SELECT INDEX_NAME, SEQ_IN_INDEX, COLUMN_NAME,",
                    StringComparison.Ordinal),
                "owner" => command.CommandText.StartsWith(
                    "SELECT CONSTRAINT_NAME, ORDINAL_POSITION, COLUMN_NAME,",
                    StringComparison.Ordinal),
                "width" => command.CommandText.StartsWith(
                        "SELECT cs.MAXLEN FROM information_schema.COLUMNS",
                        StringComparison.Ordinal)
                    || command.CommandText.StartsWith(
                        "SELECT MAXLEN FROM information_schema.CHARACTER_SETS",
                        StringComparison.Ordinal),
                "warnings" => command.CommandText == "SHOW COUNT(*) WARNINGS",
                "visited" => command.CommandText.StartsWith(
                    "SELECT NOT EXISTS (SELECT 1 FROM (",
                    StringComparison.Ordinal),
                _ => false,
            };

            if (Armed
                && Reader is null
                && selected)
            {
                Reader = new WorksetFaultReader(result, _primary, _cleanup, _empty);

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (FailDrops && command.CommandText.StartsWith("DROP TEMPORARY TABLE ", StringComparison.Ordinal))
            {
                throw DropFailure;
            }

            return ValueTask.FromResult(result);
        }
    }
}
