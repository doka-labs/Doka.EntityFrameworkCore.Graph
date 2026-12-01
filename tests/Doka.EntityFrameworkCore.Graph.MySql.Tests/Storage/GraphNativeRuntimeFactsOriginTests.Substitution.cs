namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeRuntimeFactsOriginTests
{
    private sealed class Substitution : DbCommandInterceptor
    {
        private readonly string _mode;
        private readonly string _reader;
        private readonly DataTable _synthetic;

        public Substitution(
            string reader,
            string mode,
            DataTable synthetic
        )
        {
            _reader = reader;
            _mode = mode;
            _synthetic = synthetic;
        }

        internal bool Armed { get; set; }
        internal string? HealthSql { get; set; }
        internal int Calls { get; private set; }
        internal DbDataReader? SyntheticReader { get; private set; }
        internal DbDataReader? NativeReader { get; private set; }
        internal Reader? Wrapper { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && Matches(command.CommandText)
                && _mode != "wrap")
            {
                Calls++;

                if (_mode == "suppress")
                {
                    SyntheticReader = _synthetic.CreateDataReader();

                    return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(SyntheticReader));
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
            if (Armed
                && Matches(command.CommandText)
                && _mode == "wrap")
            {
                Calls++;
                NativeReader = result;
                Wrapper = new Reader(result);

                return ValueTask.FromResult<DbDataReader>(Wrapper);
            }

            return ValueTask.FromResult(result);
        }

        private bool Matches(
            string sql
        ) => _reader switch
        {
            "runtime" => sql == "SELECT VERSION(), DATABASE(), @@innodb_page_size",
            "state" => sql == HealthSql,
            "engine" => sql.StartsWith("SELECT requested.Ordinal, actual.ENGINE FROM (", StringComparison.Ordinal),
            _ => false,
        };
    }
}
