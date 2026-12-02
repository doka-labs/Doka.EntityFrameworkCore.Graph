namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReadScopeTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphReadScopeTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    public static TheoryData<string, bool> ViewCases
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

    public static TheoryData<string, bool> ReadOnlyStores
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

    private static void ConfigureReadOnlyInstalled(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("ReadOnlyWork"));
    }

    private sealed class PauseAfterDiscoveredNode : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _discovered;
        private bool _paused;

        internal Task Reached => _reached.Task;
        internal string VisitedTable { get; private set; } = string.Empty;
        internal int Inserted { get; private set; }

        internal void Release() => _released.TrySetResult();

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            var match = Regex.Match(
                command.CommandText,
                @"^INSERT INTO (?<table>`(?:doka_g_[0-9A-Fa-f]+_v|ReadOnlyWorkVisited)`) .*\) SELECT ");

            if (!_discovered
                && result == 1
                && match.Success)
            {
                _discovered = true;
                VisitedTable = match.Groups["table"].Value;
                Inserted = result;
            }

            return ValueTask.FromResult(result);
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (_discovered
                && !_paused
                && command.CommandText != "SHOW COUNT(*) WARNINGS")
            {
                // WHY: Pause after discovery's warning reader closes, preserving its native completion proof.
                _paused = true;
                _reached.TrySetResult();
                await _released.Task.WaitAsync(cancellationToken);
            }

            return result;
        }
    }
}
