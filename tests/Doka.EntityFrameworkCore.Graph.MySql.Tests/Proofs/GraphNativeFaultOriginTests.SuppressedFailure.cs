namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeFaultOriginTests
{
    private sealed class SuppressedFailure : DbCommandInterceptor
    {
        private readonly MySqlException _failure;

        public SuppressedFailure(
            MySqlException failure
        )
        {
            _failure = failure;
        }

        internal bool Suppressed { get; private set; }
        internal bool Executed { get; private set; }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result
        )
        {
            if (command.CommandText == SuppressedSql)
            {
                Suppressed = true;

                return InterceptionResult<int>.SuppressWithResult(7);
            }

            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        ) => ValueTask.FromResult(NonQueryExecuting(command, eventData, result));

        public override int NonQueryExecuted(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result
        )
        {
            if (command.CommandText == SuppressedSql)
            {
                Executed = true;

                throw _failure;
            }

            return result;
        }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        ) => ValueTask.FromResult(NonQueryExecuted(command, eventData, result));
    }
}
