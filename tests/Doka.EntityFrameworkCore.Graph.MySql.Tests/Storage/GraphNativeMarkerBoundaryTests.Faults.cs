namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeMarkerBoundaryTests
{
    private sealed class Faults
        : DbCommandInterceptor, IDbTransactionInterceptor
    {
        private readonly DataTable _fake;
        private readonly string _mode;
        private readonly Exception _primary;

        public Faults(
            string mode,
            Exception primary,
            DataTable fake
        )
        {
            _mode = mode;
            _primary = primary;
            _fake = fake;
        }

        internal int CreatingCalls { get; private set; }
        internal int CreatedCalls { get; private set; }
        internal int WrappedReaders { get; private set; }

        /// <inheritdoc />
        public ValueTask<InterceptionResult> CreatingSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken
        )
        {
            CreatingCalls++;

            if (_mode == "throw-creating")
            {
                throw _primary;
            }

            return ValueTask.FromResult(
                _mode == "suppress-create"
                    ? InterceptionResult.Suppress()
                    : result);
        }

        /// <inheritdoc />
        public Task CreatedSavepointAsync(
            DbTransaction transaction,
            TransactionEventData eventData,
            CancellationToken cancellationToken
        )
        {
            CreatedCalls++;

            if (_mode == "throw-created")
            {
                throw _primary;
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (_mode == "rewrite-initialized"
                && result.CommandText.Contains("FROM `NativeGraphs`", StringComparison.Ordinal))
            {
                result.CommandText = "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)";
            }

            return result;
        }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.Contains("FROM `NativeGraphs`", StringComparison.Ordinal))
            {
                if (_mode == "rewrite-read")
                {
                    command.CommandText = "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)";
                }

                if (_mode == "throw-read")
                {
                    throw _primary;
                }

                if (_mode == "suppress-read")
                {
                    return ValueTask.FromResult(
                        InterceptionResult<DbDataReader>.SuppressWithResult(
                            _fake.CreateDataReader()));
                }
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
            if (command.CommandText.Contains("FROM `NativeGraphs`", StringComparison.Ordinal)
                && _mode is "wrap-read" or "dispose-read")
            {
                WrappedReaders++;

                return ValueTask.FromResult<DbDataReader>(
                    new Reader(
                        result,
                        _mode == "dispose-read"
                            ? _primary
                            : null));
            }

            return ValueTask.FromResult(result);
        }
    }
}
