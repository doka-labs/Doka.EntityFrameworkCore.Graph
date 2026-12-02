namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTypedPointReaderOwnershipTests
{
    private sealed class OrdinaryCancellationFault : DbCommandInterceptor
    {
        private readonly ReaderFault _cleanup;
        private readonly CancellationTokenSource _operation;

        public OrdinaryCancellationFault(
            CancellationTokenSource operation
        )
        {
            _operation = operation;
            _cleanup = new ReaderFault("ordinary-control", operation);
        }

        internal int ExecutedCount { get; private set; }
        internal MySqlDataReader? NativeReader { get; private set; }
        internal OwnedReader? Reader { get; private set; }
        internal DbDataReader? ClosingReader { get; private set; }
        internal DbDataReader? DisposingReader { get; private set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (eventData.CommandSource is CommandSource.LinqQuery
                && command.CommandText.Contains("`TypedReaderEdges`", StringComparison.Ordinal))
            {
                ExecutedCount++;
                NativeReader = Assert.IsType<MySqlDataReader>(result);
                Reader = new OwnedReader(result, _cleanup, "ordinary-control");
                _operation.Cancel();

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult> DataReaderClosingAsync(
            DbCommand command,
            DataReaderClosingEventData eventData,
            InterceptionResult result
        )
        {
            if (ReferenceEquals(eventData.DataReader, Reader))
            {
                ClosingReader = eventData.DataReader;
            }

            return ValueTask.FromResult(result);
        }

        public override InterceptionResult DataReaderDisposing(
            DbCommand command,
            DataReaderDisposingEventData eventData,
            InterceptionResult result
        )
        {
            if (ReferenceEquals(eventData.DataReader, Reader))
            {
                DisposingReader = eventData.DataReader;
            }

            return result;
        }
    }
}
