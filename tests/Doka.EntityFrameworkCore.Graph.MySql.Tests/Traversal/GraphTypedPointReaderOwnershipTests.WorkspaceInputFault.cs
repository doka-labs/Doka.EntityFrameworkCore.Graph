namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTypedPointReaderOwnershipTests
{
    private sealed class WorkspaceInputFault : DbCommandInterceptor
    {
        private readonly string _name;
        private readonly string _schedule;

        public WorkspaceInputFault(
            string name,
            string schedule
        )
        {
            _name = name;
            _schedule = schedule;
        }

        internal bool Armed { get; set; }
        internal Action? Release { get; set; }
        internal int ExecutingCount { get; private set; }
        internal int ExecutedCount { get; private set; }
        internal Exception Primary { get; } = new IOException("Host failed after genuine scratch completion.");

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (Matches(result)
                && _schedule is "initialized-release")
            {
                Release!();
            }

            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Matches(command))
            {
                ExecutingCount++;

                if (_schedule is "executing-release")
                {
                    Release!();
                }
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
            if (Matches(command))
            {
                ExecutedCount++;

                if (_schedule is "executed-release" or "executed-throw-release")
                {
                    Release!();
                }

                if (_schedule is "executed-throw-release")
                {
                    throw Primary;
                }
            }

            return ValueTask.FromResult(result);
        }

        private bool Matches(
            DbCommand command
        ) => Armed
            && command.CommandText.StartsWith($$"""INSERT INTO `{{_name}}`""", StringComparison.Ordinal);
    }
}
