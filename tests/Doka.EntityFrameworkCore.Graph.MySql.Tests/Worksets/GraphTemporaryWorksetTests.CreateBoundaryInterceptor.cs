namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporaryWorksetTests
{
    private sealed class CreateBoundaryInterceptor : DbCommandInterceptor
    {
        private readonly bool _collision;

        internal CreateBoundaryInterceptor(
            bool collision,
            bool nativeTimeout = false
        )
        {
            _collision = collision;
            Failure = NativeCompletionFault.Create(nativeTimeout, "Observed post-CREATE completion failure.");
        }

        internal string? Table { get; private set; }
        internal bool Triggered { get; private set; }
        internal int? NativeCount { get; private set; }
        internal long? RowsBeforeFailure { get; private set; }
        internal Exception Failure { get; }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (_collision && Select(command))
            {
                await using var host = command.Connection!.CreateCommand();
                host.Transaction = command.Transaction;
                host.CommandText = $$"""CREATE TEMPORARY TABLE {{Table}} (Marker int NOT NULL)""";
                await host.ExecuteNonQueryAsync(cancellationToken);
                host.CommandText = $$"""INSERT INTO {{Table}} VALUES (777)""";
                await host.ExecuteNonQueryAsync(cancellationToken);
            }

            return result;
        }

        public override async ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (!_collision
                && Select(command))
            {
                NativeCount = result;
                await using var observed = command.Connection!.CreateCommand();
                observed.Transaction = command.Transaction;
                observed.CommandText = $$"""SELECT COUNT(*) FROM {{Table}}""";
                RowsBeforeFailure = Convert.ToInt64(
                    await observed.ExecuteScalarAsync(cancellationToken),
                    CultureInfo.InvariantCulture);

                throw Failure;
            }

            return result;
        }

        private bool Select(
            DbCommand command
        )
        {
            var match = GraphNativeSqlPatterns
                .TemporaryTable()
                .Match(command.CommandText);

            if (Triggered || !match.Success)
            {
                return false;
            }

            Table = match.Groups["table"].Value;
            Triggered = true;

            return true;
        }
    }
}
