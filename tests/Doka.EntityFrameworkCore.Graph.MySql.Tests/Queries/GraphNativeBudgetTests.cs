namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeBudgetTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphNativeBudgetTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    public static TheoryData<string, bool> BudgetDimensions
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

    public static TheoryData<string, bool> ProofCases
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

    public static TheoryData<string, bool, string> PathProofCases
    {
        get
        {
            var cases = new TheoryData<string, bool, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var shortest in new[] { false, true })
                {
                    cases.Add(target.Alias, shortest, "found");
                    cases.Add(target.Alias, shortest, "no-route");
                    cases.Add(target.Alias, shortest, "unknown");
                }
            }

            return cases;
        }
    }

    public static TheoryData<string, string> ExploratoryTerminals
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "reachability");
                cases.Add(target.Alias, "find");
                cases.Add(target.Alias, "shortest");
            }

            return cases;
        }
    }

    private static async Task SeedLinearPrefixAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        seed.Add(new NativeGraphInstance { Id = 7 });
        seed.AddRange(
            new NativeNode
            {
                GraphId = 7,
                Id = 1,
            },
            new NativeNode
            {
                GraphId = 7,
                Id = 2,
            },
            new NativeNode
            {
                GraphId = 7,
                Id = 3,
            });

        seed.Add(
            new NativeEdge
            {
                GraphId = 7,
                FromId = 1,
                ToId = 2,
            });

        await seed.SaveChangesAsync(cancellationToken);
    }

    private static void ConfigureInstalledScalar(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("BudgetWork"));
    }

    private sealed class ManualExecutionClock : TimeProvider
    {
        private long _timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Volatile.Read(ref _timestamp);

        internal void Advance(
            TimeSpan elapsed
        ) => Interlocked.Add(ref _timestamp, elapsed.Ticks);
    }

    private sealed class AdvanceAfterNativeRead : DbCommandInterceptor
    {
        private readonly ManualExecutionClock _clock;

        internal AdvanceAfterNativeRead(
            ManualExecutionClock clock
        )
        {
            _clock = clock;
        }

        internal bool Advanced { get; private set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Advanced
                && command.CommandText.StartsWith("SELECT VERSION()", StringComparison.Ordinal))
            {
                Advanced = true;
                _clock.Advance(TimeSpan.FromTicks(11));
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class FailFirstOwnedDrop : DbCommandInterceptor
    {
        internal bool Triggered { get; private set; }
        internal InvalidOperationException Failure { get; } = new("Observed required temporary cleanup failure.");

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Triggered
                && command.CommandText.StartsWith("DROP TEMPORARY TABLE ", StringComparison.Ordinal))
            {
                Triggered = true;
                throw Failure;
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class CancelAfterSuccessfulHelper : DbCommandInterceptor
    {
        private readonly CancellationTokenSource _canceled;
        private readonly bool _installed;

        internal CancelAfterSuccessfulHelper(
            bool installed,
            CancellationTokenSource canceled
        )
        {
            _installed = installed;
            _canceled = canceled;
        }

        internal bool Triggered { get; private set; }
        internal int AffectedRows { get; private set; }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            var selected = _installed
                ? command.CommandText.StartsWith("INSERT INTO `BudgetWorkOwner` ", StringComparison.Ordinal)
                : command.CommandText.StartsWith("CREATE TEMPORARY TABLE ", StringComparison.Ordinal);

            if (!Triggered && selected)
            {
                Triggered = true;
                AffectedRows = result;
                _canceled.Cancel();
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class CaptureReadOnlyRejection : DbCommandInterceptor
    {
        internal MySqlException? Failure { get; private set; }

        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (eventData.Exception is MySqlException { Number: 1792 } failure)
            {
                Failure ??= failure;
            }

            return Task.CompletedTask;
        }
    }
}
