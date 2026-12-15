namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativePhysicalSourceTests
{
    private sealed class ParameterRedirect : DbCommandInterceptor
    {
        private readonly bool _pageBoundary;
        private readonly string _stage;

        public ParameterRedirect(
            string stage,
            bool pageBoundary
        )
        {
            _stage = stage;
            _pageBoundary = pageBoundary;
        }

        internal int Calls { get; private set; }
        internal object? Before { get; private set; }
        internal object? After { get; private set; }

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (_stage == "initialized")
            {
                Redirect(result);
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
                Redirect(command);
            }

            return ValueTask.FromResult(result);
        }

        private void Redirect(
            DbCommand command
        )
        {
            if (!IsPhysical(GraphStatementText.WithoutSortSetting(command.CommandText))
                || command.CommandText.Contains(" LIMIT ", StringComparison.Ordinal) != _pageBoundary)
            {
                return;
            }

            Calls++;
            var parameter = command
                .Parameters
                .Cast<DbParameter>()
                .Single(value => value.Value is "missing");

            Before = parameter.Value;
            parameter.Value = "Alpha";
            After = parameter.Value;
        }
    }
}
