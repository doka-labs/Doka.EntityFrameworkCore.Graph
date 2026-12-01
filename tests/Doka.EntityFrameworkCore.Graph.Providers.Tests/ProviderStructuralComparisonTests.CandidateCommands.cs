namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderStructuralComparisonTests
{
    internal sealed class CandidateCommands : DbCommandInterceptor
    {
        private readonly List<Command> _commands = [];
        internal bool Enabled { get; set; }
        internal CancellationTokenSource? CancelAfterVisited { get; set; }
        internal bool CanceledAfterExecution { get; private set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (Enabled
                && !CanceledAfterExecution
                && CancelAfterVisited is { } cancellation
                && command.CommandText.Contains("Sequence", StringComparison.Ordinal)
                && (command.CommandText.Contains("dg_pair_visited_", StringComparison.Ordinal)
                    || command.CommandText.Contains("PairWorkVisited", StringComparison.Ordinal)))
            {
                CanceledAfterExecution = true;
                cancellation.Cancel();
            }

            return ValueTask.FromResult(result);
        }

        internal Command[] Drain()
        {
            var result = _commands.ToArray();
            _commands.Clear();

            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>>
            ReaderExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<DbDataReader> result,
                CancellationToken cancellationToken = default
            )
        {
            Record(command);

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>>
            NonQueryExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<int> result,
                CancellationToken cancellationToken = default
            )
        {
            Record(command);

            return ValueTask.FromResult(result);
        }

        private void Record(
            DbCommand command
        )
        {
            if (Enabled)
            {
                _commands.Add(
                    new Command(
                        command.CommandText,
                        command
                            .Parameters
                            .Cast<DbParameter>()
                            .Select(parameter => parameter.Value)
                            .OfType<string>()

                            // WHY: Keep this eager materialization explicit instead of using a spread.
                            // ReSharper disable once UseCollectionExpression
                            .ToArray()));
            }
        }
    }
}
