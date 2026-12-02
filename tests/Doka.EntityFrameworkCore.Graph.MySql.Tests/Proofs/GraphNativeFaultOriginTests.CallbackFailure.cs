namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeFaultOriginTests
{
    private sealed class CallbackFailure : DbCommandInterceptor
    {
        private readonly MySqlException _failure;
        private readonly string _profile;

        public CallbackFailure(
            string profile,
            MySqlException failure
        )
        {
            _profile = profile;
            _failure = failure;
        }

        internal bool Armed { get; set; }
        internal bool Triggered { get; private set; }
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override InterceptionResult<DbCommand> CommandCreating(
            CommandCorrelatedEventData eventData,
            InterceptionResult<DbCommand> result
        )
        {
            Fail("creating");

            return result;
        }

        public override DbCommand CommandCreated(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            Fail("created");

            return result;
        }

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            Fail("initialized");

            return result;
        }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result
        )
        {
            Fail("sync-executing");

            return result;
        }

        public override int NonQueryExecuted(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result
        )
        {
            Fail("sync-executed");

            return result;
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            await FailAsync("async-executing", "pending-executing");

            return result;
        }

        public override async ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            await FailAsync("async-executed", "pending-executed");

            return result;
        }

        private void Fail(
            string candidate
        )
        {
            if (Armed
                && !Triggered
                && _profile == candidate)
            {
                Triggered = true;

                throw _failure;
            }
        }

        private async ValueTask FailAsync(
            string immediate,
            string pending
        )
        {
            // WHY: The arranged callback fault must retain precedence, including after suspension; request cancellation
            // must not replace this test oracle.

            if (!Armed
                || Triggered
                || (_profile != immediate && _profile != pending))
            {
                return;
            }

            Triggered = true;

            if (_profile == pending)
            {
                Entered.SetResult();
                await Release.Task;
            }

            throw _failure;
        }
    }
}
