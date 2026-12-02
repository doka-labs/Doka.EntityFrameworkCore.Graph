namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeWorkspaceCommandTests
{
    private sealed class WorkspaceFault : DbCommandInterceptor
    {
        private readonly string _name;
        private readonly CancellationTokenSource _operation;
        private readonly string _schedule;

        public WorkspaceFault(
            string name,
            string schedule,
            CancellationTokenSource operation
        )
        {
            _name = name;
            _schedule = schedule;
            _operation = operation;
        }

        internal bool Armed { get; set; }
        internal int NativeExecutions { get; private set; }
        internal int DropAttempts { get; private set; }
        internal int Mutations { get; private set; }

        internal Exception Primary { get; } =
            new InvalidOperationException("Host callback after native CREATE failed.");

        internal Exception Cleanup { get; } = new IOException("Independent workspace DROP callback failed.");

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Matches(command))
            {
                return ValueTask.FromResult(result);
            }

            var create = command.CommandText.StartsWith("CREATE TEMPORARY TABLE ", StringComparison.Ordinal);
            var drop = command.CommandText.StartsWith("DROP TEMPORARY TABLE ", StringComparison.Ordinal);

            if (drop)
            {
                DropAttempts++;

                if (_schedule is "primary-cleanup")
                {
                    throw Cleanup;
                }
            }

            if ((_schedule is "suppress-create" && create)
                || (_schedule is "suppress-drop" && drop))
            {
                return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(991));
            }

            if (_schedule is "mutate-insert"
                && command.CommandText.StartsWith("INSERT INTO ", StringComparison.Ordinal))
            {
                command.Parameters[0].Value = 99L;
                Mutations++;
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Matches(command))
            {
                return ValueTask.FromResult(result);
            }

            var create = command.CommandText.StartsWith("CREATE TEMPORARY TABLE ", StringComparison.Ordinal);
            var suppressed = (_schedule is "suppress-create" && create)
                || (_schedule is "suppress-drop"
                    && command.CommandText.StartsWith("DROP TEMPORARY TABLE ", StringComparison.Ordinal));

            if (!suppressed)
            {
                NativeExecutions++;
            }

            if (create && _schedule is "throw-create" or "primary-cleanup")
            {
                throw Primary;
            }

            if (create && _schedule is "cancel-create")
            {
                _operation.Cancel();
            }

            return ValueTask.FromResult(
                _schedule is "forge-result"
                    ? 991
                    : result);
        }

        private bool Matches(
            DbCommand command
        ) => Armed
            && command.CommandText.Contains($$"""`{{_name}}`""", StringComparison.Ordinal);
    }
}
