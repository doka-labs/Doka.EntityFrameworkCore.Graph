namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativePhysicalSourceTests
{
    private sealed class PointParameterMutation : DbCommandInterceptor
    {
        private readonly string _stage;

        public PointParameterMutation(
            string stage
        )
        {
            _stage = stage;
        }

        internal int Calls { get; private set; }
        internal bool NativeCommand { get; private set; }
        internal object? Before { get; private set; }
        internal object? After { get; private set; }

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

        private void Mutate(
            DbCommand command
        )
        {
            if (!IsPoint(GraphStatementText.WithoutSortSetting(command.CommandText)))
            {
                return;
            }

            Calls++;
            NativeCommand = command is MySqlCommand;
            var parameter = command
                .Parameters
                .Cast<DbParameter>()
                .First(value => value.Value is byte[]);

            Before = parameter.Value;
            ((byte[])parameter.Value!)[0] = 255;
            After = parameter.Value;
        }
    }
}
