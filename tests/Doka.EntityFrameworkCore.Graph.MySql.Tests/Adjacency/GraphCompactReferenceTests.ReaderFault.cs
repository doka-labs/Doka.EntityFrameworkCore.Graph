namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCompactReferenceTests
{
    /// <summary>Faults a real selected reader and observes the unchanged native duplicate object.</summary>
    private sealed class ReaderFault : DbCommandInterceptor
    {
        private readonly Exception? _cleanupFailure;
        private readonly Exception? _readFailure;

        public ReaderFault(
            Exception? readFailure,
            Exception? cleanupFailure
        )
        {
            _readFailure = readFailure;
            _cleanupFailure = cleanupFailure;
        }

        internal string ReadPrefix { get; set; } = "unarmed";
        internal string InsertPrefix { get; set; } = "unarmed";
        internal bool Enabled { get; set; }
        internal bool OnlyAfterDuplicate { get; init; }
        internal Func<CancellationToken, Task>? BeforeInsert { get; set; }
        internal bool Injected { get; private set; }
        internal MySqlException? Duplicate { get; private set; }
        internal FaultReader? Reader { get; private set; }

        /// <inheritdoc />
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Injected
                && BeforeInsert is { } inject
                && command.CommandText.StartsWith(InsertPrefix, StringComparison.Ordinal))
            {
                Injected = true;
                await inject(cancellationToken);
            }

            return result;
        }

        /// <inheritdoc />
        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.StartsWith(InsertPrefix, StringComparison.Ordinal)
                && eventData.Exception is MySqlException { Number: 1062 } duplicate)
            {
                Duplicate = duplicate;
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (Enabled
                && Reader is null
                && (!OnlyAfterDuplicate || Duplicate is not null)
                && command.CommandText.StartsWith(ReadPrefix, StringComparison.Ordinal))
            {
                Reader = new FaultReader(result, _readFailure, _cleanupFailure);

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }
}
