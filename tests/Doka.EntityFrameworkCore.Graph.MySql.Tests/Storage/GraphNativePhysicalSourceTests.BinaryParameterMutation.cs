namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativePhysicalSourceTests
{
    private sealed class BinaryParameterMutation : DbCommandInterceptor
    {
        private readonly bool _pageBoundary;
        private readonly string _stage;

        public BinaryParameterMutation(
            string stage,
            bool pageBoundary
        )
        {
            _stage = stage;
            _pageBoundary = pageBoundary;
        }

        internal int Calls { get; private set; }
        internal bool NativeCommand { get; private set; }
        internal byte[]? Before { get; private set; }
        internal byte[]? After { get; private set; }
        internal object? BeforeReference { get; private set; }
        internal object? AfterReference { get; private set; }
        internal int Executed { get; private set; }

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (_stage == "initialized")
            {
                Mutate(result);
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
            if (_stage == "executing")
            {
                Mutate(command);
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
            if (Matches(GraphStatementText.WithoutSortSetting(command.CommandText)))
            {
                Executed++;
            }

            return ValueTask.FromResult(result);
        }

        private void Mutate(
            DbCommand command
        )
        {
            if (!Matches(GraphStatementText.WithoutSortSetting(command.CommandText)))
            {
                return;
            }

            Calls++;
            NativeCommand = command is MySqlCommand;
            var parameter = command
                .Parameters
                .Cast<DbParameter>()
                .Single(value => value.Value is byte[]);

            var bytes = parameter.Value as byte[]
                ?? throw new InvalidOperationException("The actual physical binary parameter is absent.");

            BeforeReference = parameter.Value;
            Before = (byte[])bytes.Clone();

            // WHY: Replacing Value would miss aliases between the command and retained expected bytes.
            bytes[0] = 2;
            AfterReference = parameter.Value;
            After = (byte[])bytes.Clone();
        }

        private bool Matches(
            string sql
        ) => IsPhysical(sql) && sql.Contains(" LIMIT ", StringComparison.Ordinal) == _pageBoundary;
    }
}
