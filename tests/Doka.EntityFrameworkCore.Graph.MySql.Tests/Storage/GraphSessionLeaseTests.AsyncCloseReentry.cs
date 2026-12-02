namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSessionLeaseTests
{
    /// <summary>Resumes a real EF callback only after the native close Task has been published to its caller.</summary>
    private sealed class AsyncCloseReentry : DbConnectionInterceptor
    {
        private readonly bool _caught;
        private readonly bool _dispose;

        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private MySqlGraphSessionLease? _lease;

        public AsyncCloseReentry(
            bool dispose,
            bool caught
        )
        {
            _dispose = dispose;
            _caught = caught;
        }

        internal Task Reached => _reached.Task;
        internal Task<Exception?>? Attempt { get; private set; }
        internal bool AttemptWasImmediate { get; private set; }
        internal Exception? ReentryError { get; private set; }
        internal int CloseAttempts { get; private set; }

        internal Exception CycleFailure { get; } = new InvalidOperationException(
            "The lifecycle call depends on the same close whose callback is awaiting it.");

        internal void Bind(
            MySqlGraphSessionLease lease
        ) => _lease = lease;

        internal void Release() => _released.TrySetResult();

        public override async ValueTask<InterceptionResult> ConnectionClosingAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result
        )
        {
            CloseAttempts++;

            if (_lease is not { } lease)
            {
                return result;
            }

            _lease = null;
            _reached.TrySetResult();
            await _released.Task;

            // WHY: Both this callback and the test drain the same recorded outcome, so materialize once.
            Attempt = _dispose
                ? Record
                    .ExceptionAsync(async () => await lease.DisposeAsync())
                    .AsTask()
                : Record
                    .ExceptionAsync(async () => await lease.CloseOpenReferenceAsync())
                    .AsTask();

            AttemptWasImmediate = Attempt.IsCompleted;

            if (!AttemptWasImmediate)
            {
                // WHY: Under the unfixed owner this Task awaits our own callback. Fault the outer
                // close, then let the test drain both Tasks; never use a timeout to escape the cycle.
                throw CycleFailure;
            }

            ReentryError = await Attempt;

            if (!_caught)
            {
                GraphReadCleanup.Throw(ReentryError);
            }

            return result;
        }
    }
}
