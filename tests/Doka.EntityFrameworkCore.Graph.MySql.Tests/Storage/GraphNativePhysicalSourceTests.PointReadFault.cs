namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativePhysicalSourceTests
{
    private sealed class PointReadFault : DbCommandInterceptor
    {
        private readonly string _mode;
        private readonly Exception _primary;

        private PhysicalReadObservation? _observation;

        public PointReadFault(
            string mode,
            Exception primary
        )
        {
            _mode = mode;
            _primary = primary;
        }

        internal int Calls { get; private set; }
        internal int ManagedReads => _observation?.ReadCalls ?? 0;
        internal bool WrapperDisposed => _observation?.Disposed is true;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (IsPoint(GraphStatementText.WithoutSortSetting(command.CommandText))
                && _mode is "suppress" or "rewrite" or "throw")
            {
                Calls++;

                if (_mode == "throw")
                {
                    throw _primary;
                }

                if (_mode == "suppress")
                {
                    var fake = new DataTable();
                    fake.Columns.Add("Value", typeof(int));
                    fake.Rows.Add(1);

                    return ValueTask.FromResult(
                        InterceptionResult<DbDataReader>.SuppressWithResult(fake.CreateDataReader()));
                }

                command.CommandText = "SELECT 1";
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
            if (IsPoint(GraphStatementText.WithoutSortSetting(command.CommandText))
                && _mode is "wrap" or "dispose")
            {
                Calls++;
                _observation = new PhysicalReadObservation();
                var wrapper = new PhysicalReader(
                    result,
                    _mode == "dispose"
                        ? _primary
                        : null,
                    _observation);

                return ValueTask.FromResult<DbDataReader>(wrapper);
            }

            return ValueTask.FromResult(result);
        }
    }
}
