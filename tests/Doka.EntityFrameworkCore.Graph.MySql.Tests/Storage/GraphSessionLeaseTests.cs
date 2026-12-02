namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises the real shared lease before typed graph binding and across native ownership failures.</summary>
public sealed partial class GraphSessionLeaseTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphSessionLeaseTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, bool> OverlapCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    public static TheoryData<string, bool, bool> AsyncReentryCases
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false, false);
                cases.Add(target.Alias, false, true);
                cases.Add(target.Alias, true, false);
                cases.Add(target.Alias, true, true);
            }

            return cases;
        }
    }

    /// <summary>Pauses the actual EF close attempt without creating another native command or reader.</summary>
    private sealed class CloseBarrier : DbConnectionInterceptor
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task Reached => _reached.Task;
        internal int CloseAttempts { get; private set; }

        internal void Release() => _released.TrySetResult();

        public override async ValueTask<InterceptionResult> ConnectionClosingAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result
        )
        {
            CloseAttempts++;

            if (CloseAttempts == 1)
            {
                _reached.TrySetResult();
                await _released.Task;
            }

            return result;
        }
    }

    /// <summary>Reenters from EF's synchronous close-start interval before the real close Task is published.</summary>
    private sealed class ReentrantClose : DbConnectionInterceptor
    {
        private readonly CancellationToken _cancellationToken;

        private GraphExecutionScope? _execution;
        private MySqlGraphSessionLease? _lease;
        private GraphContextRental _rental;

        public ReentrantClose(
            CancellationToken cancellationToken
        )
        {
            _cancellationToken = cancellationToken;
        }

        internal Exception? DisposalError { get; private set; }
        internal Exception? OpenError { get; private set; }
        internal int Reentries { get; private set; }

        internal void Bind(
            MySqlGraphSessionLease lease,
            GraphContextRental rental,
            GraphExecutionScope execution
        )
        {
            _lease = lease;
            _rental = rental;
            _execution = execution;
        }

        public override async ValueTask<InterceptionResult> ConnectionClosingAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result
        )
        {
            if (_lease is { } lease)
            {
                _lease = null;
                Reentries++;
                DisposalError = await Record.ExceptionAsync(async () => await lease.DisposeAsync());
                OpenError = await Record.ExceptionAsync(async () =>
                    await MySqlGraphSessionLease.OpenAsync(
                        _rental,
                        _execution ?? throw new InvalidOperationException("The reentry fixture has no execution."),
                        null,
                        _cancellationToken));
            }

            return result;
        }
    }

    /// <summary>Fails one actual EF connection boundary, then allows independent gate-recovery probes.</summary>
    private sealed class ConnectionFaults : DbConnectionInterceptor
    {
        private bool _failClose;
        private bool _failOpen;

        internal ConnectionFaults(
            bool failOpen,
            bool failClose
        )
        {
            _failOpen = failOpen;
            _failClose = failClose;
        }

        internal Exception OpenFailure { get; } = new InvalidOperationException("Lease open boundary failed.");
        internal Exception CloseFailure { get; } = new InvalidOperationException("Lease close boundary failed.");
        internal int OpenAttempts { get; private set; }
        internal int CloseAttempts { get; private set; }

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            OpenAttempts++;

            if (_failOpen)
            {
                _failOpen = false;
                throw OpenFailure;
            }

            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult> ConnectionClosingAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result
        )
        {
            CloseAttempts++;

            if (_failClose)
            {
                _failClose = false;
                throw CloseFailure;
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Expires only after the actual native open; it imposes no wall-clock performance threshold.</summary>
    private sealed class OpenConnectionClock : TimeProvider
    {
        private readonly DbConnection _connection;

        private bool _opened;

        public OpenConnectionClock(
            DbConnection connection
        )
        {
            _connection = connection;
        }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            _opened |= _connection.State is ConnectionState.Open;

            return _opened
                ? 1
                : 0;
        }
    }
}
