namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeObservationLifetimeTests
{
    private sealed class CatalogSuspension : DbCommandInterceptor
    {
        private readonly CancellationToken _cleanupToken;
        private readonly string _phase;

        public CatalogSuspension(
            string phase,
            CancellationToken cleanupCancellationToken
        )
        {
            _phase = phase;
            _cleanupToken = cleanupCancellationToken;
        }

        internal CancellationToken ForwardToken { get; private set; }
        internal int Calls { get; private set; }
        internal DbDataReader? NativeReader { get; private set; }

        internal TaskCompletionSource<bool> Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource<bool> Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText == CatalogSql)
            {
                ForwardToken = cancellationToken;
            }

            if (_phase == "executing"
                && command.CommandText == CatalogSql)
            {
                Calls++;
                Entered.TrySetResult(true);
                await Release.Task.WaitAsync(cancellationToken);
            }

            return result;
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText == CatalogSql)
            {
                NativeReader = result;
            }

            return ValueTask.FromResult(result);
        }

        public override async ValueTask<InterceptionResult> DataReaderClosingAsync(
            DbCommand command,
            DataReaderClosingEventData eventData,
            InterceptionResult result
        )
        {
            if (_phase == "cleanup"
                && command.CommandText == CatalogSql)
            {
                Calls++;
                Entered.TrySetResult(true);
                await Release.Task.WaitAsync(_cleanupToken);
            }

            return result;
        }
    }
}
