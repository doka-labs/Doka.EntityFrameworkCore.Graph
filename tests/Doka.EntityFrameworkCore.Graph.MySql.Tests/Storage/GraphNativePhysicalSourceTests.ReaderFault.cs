namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativePhysicalSourceTests
{
    private sealed class ReaderFault : DbCommandInterceptor
    {
        private readonly CancellationTokenSource? _cancellation;
        private readonly string _mode;

        private readonly List<PhysicalReadObservation> _observations = [];
        private readonly bool _pageBoundary;
        private readonly bool _payloadOnly;
        private readonly Exception _primary;

        public ReaderFault(
            string mode,
            bool pageBoundary,
            Exception primary,
            CancellationTokenSource? cancellation = null,
            bool payloadOnly = false
        )
        {
            _mode = mode;
            _pageBoundary = pageBoundary;
            _primary = primary;
            _cancellation = cancellation;
            _payloadOnly = payloadOnly;
        }

        internal int Calls => RangeCalls + MaximumCalls + PayloadCalls;
        internal int RangeCalls { get; private set; }
        internal int MaximumCalls { get; private set; }
        internal int PayloadCalls { get; private set; }
        internal int ManagedReads => _observations.Sum(observation => observation.ReadCalls);

        internal bool WrapperDisposed
            => _observations.Count > 0 && _observations.All(observation => observation.Disposed);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Matches(GraphStatementText.WithoutSortSetting(command.CommandText))
                && _mode is "suppress" or "rewrite" or "throw")
            {
                RecordCall(GraphStatementText.WithoutSortSetting(command.CommandText));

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
            if (Matches(GraphStatementText.WithoutSortSetting(command.CommandText))
                && _mode is "wrap" or "dispose")
            {
                RecordCall(GraphStatementText.WithoutSortSetting(command.CommandText));
                var observation = new PhysicalReadObservation();
                var wrapper = new PhysicalReader(
                    result,
                    _mode == "dispose"
                        ? _primary
                        : null,
                    observation);

                _observations.Add(observation);
                _cancellation?.Cancel();

                return ValueTask.FromResult<DbDataReader>(wrapper);
            }

            return ValueTask.FromResult(result);
        }

        private bool Matches(
            string sql
        ) => IsPhysical(sql)
            && sql.Contains(" LIMIT ", StringComparison.Ordinal) == _pageBoundary
            && (!_payloadOnly || IsPayload(sql));

        private void RecordCall(
            string sql
        )
        {
            if (IsMaximum(sql))
            {
                MaximumCalls++;
            }
            else if (IsPayload(sql))
            {
                PayloadCalls++;
            }
            else
            {
                RangeCalls++;
            }
        }
    }
}
