namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofEpochTests
{
    /// <summary>Transfers one real native reader from a Host callback after an independently swallowed fault.</summary>
    private sealed class SuppressingHostReader : DbCommandInterceptor, IDisposable
    {
        internal const string Trigger = "SELECT 7 AS `OuterEpochReader`";
        private readonly string _mode;
        private DbCommand? _command;
        private bool _entered;

        public SuppressingHostReader(
            string mode
        )
        {
            _mode = mode;
        }

        internal DbContext? Other { get; set; }
        internal Exception? Swallowed { get; private set; }
        internal TransferredReader? Transferred { get; private set; }

        public void Dispose() => _command?.Dispose();

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result
        ) => command.CommandText == Trigger && !_entered
            ? Transfer()
            : result;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText != Trigger || _entered)
            {
                return ValueTask.FromResult(result);
            }

            return _mode is "async-pending"
                ? TransferAsync(cancellationToken)
                : ValueTask.FromResult(Transfer());
        }

        private InterceptionResult<DbDataReader> Transfer()
        {
            _entered = true;
            var other = Other ?? throw new InvalidOperationException("The real transfer context is missing.");

            try
            {
                other.Database.ExecuteSqlRaw("SELECT `MissingEpochColumn` FROM `NativeGraphs`");
            }
            catch (Exception failure)
            {
                Swallowed = failure;
            }

            _command = other
                .Database
                .GetDbConnection()
                .CreateCommand();

            _command.Transaction = other.Database.CurrentTransaction!.GetDbTransaction();
            _command.CommandText = "SELECT 42";
            Transferred = new TransferredReader(_command.ExecuteReader());

            return InterceptionResult<DbDataReader>.SuppressWithResult(Transferred);
        }

        private async ValueTask<InterceptionResult<DbDataReader>> TransferAsync(
            CancellationToken cancellationToken
        )
        {
            _entered = true;
            await Task.Yield();
            var other = Other ?? throw new InvalidOperationException("The real transfer context is missing.");

            try
            {
                await other.Database.ExecuteSqlRawAsync(
                    "SELECT `MissingEpochColumn` FROM `NativeGraphs`",
                    cancellationToken);
            }
            catch (Exception failure)
            {
                Swallowed = failure;
            }

            _command = other
                .Database
                .GetDbConnection()
                .CreateCommand();

            _command.Transaction = other.Database.CurrentTransaction!.GetDbTransaction();
            _command.CommandText = "SELECT 42";
            Transferred = new TransferredReader(await _command.ExecuteReaderAsync(cancellationToken));

            return InterceptionResult<DbDataReader>.SuppressWithResult(Transferred);
        }
    }
}
