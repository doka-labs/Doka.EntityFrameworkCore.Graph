namespace Doka.EntityFrameworkCore.Graph.Tooling.Tests;

/// <summary>Runs the native node-index maintenance workload at scale and both native storage Dry jobs.</summary>
public sealed class NodeIndexNativeMaintenanceBenchmarkTests
{
    private readonly ITestOutputHelper _output;

    /// <summary>Retains actual native BenchmarkDotNet report locations.</summary>
    /// <param name="output">The test output owner.</param>
    public NodeIndexNativeMaintenanceBenchmarkTests(
        ITestOutputHelper output
    )
    {
        _output = output;
    }

    /// <summary>Executes one actual 100,000-node native maintenance operation.</summary>
    [Theory(Explicit = true, DisableParallelization = true)]
    [InlineData(GraphNodeIndexStorage.Process)]
    [InlineData(GraphNodeIndexStorage.Database)]
    public async Task SetupCandidateAsync_LargeNativeQualificationRecordsThe_CompleteMaintenanceFootprint(
        GraphNodeIndexStorage storage
    )
    {
        // Arrange
        var candidate = new NativeNodeIndexMaintenanceBenchmarks
        {
            Engine = GraphBenchmarkDatabase.Engines[0],
            Nodes = 100000,
            Storage = storage,
        };

        try
        {
            // Act
            await candidate.SetupCandidateAsync();

            // Assert
            var observed = Assert.IsType<NativeMaintenanceQualification>(candidate.Qualification);
            _output.WriteLine(observed.ToString());
            Assert.Equal(1, observed.SavedRows);
            Assert.Equal(99999, observed.ActiveRows);
            Assert.True(observed.Valid);
            Assert.True(observed.InterceptedCommands > 0);

            if (candidate.Engine.StartsWith("mariadb", StringComparison.Ordinal)
                || candidate.Engine.StartsWith("mysql", StringComparison.Ordinal))
            {
                Assert.True(observed.DriverExecuteActivities is > 0);
            }

            Assert.True(observed.PeakRetained > 0);
            Assert.True(observed.ExaminedWork > 0);
            Assert.Equal(0, observed.RemainingRetained);
        }
        finally
        {
            await candidate.CleanupAsync();
        }
    }

    /// <summary>Runs the ordinary and active-index Host-save methods on the actual native engine, in both
    /// storage forms.</summary>
    [Fact(Explicit = true, DisableParallelization = true)]
    public void Run_BothNativeStorage_FormsExecuteRealDrySaves()
    {
        // Arrange
        var artifacts = Path.Combine(
            Path.GetTempPath(),
            "doka-graph-node-index-native-smoke",
            Guid
                .NewGuid()
                .ToString("N"));

        GraphNodeIndexStorage[] storages = [GraphNodeIndexStorage.Process, GraphNodeIndexStorage.Database];
        var prepared = new BenchmarkRunInfo[storages.Length];

        for (var index = 0; index < prepared.Length; index++)
        {
            var config = ManualConfig
                .Create(DefaultConfig.Instance)
                .AddFilter(new NativeInputs(storages[index]))
                .AddJob(Job.Dry.WithRuntime(CoreRuntime.Core10_0));

            prepared[index] = BenchmarkSmokeSelection.DryBenchmarks(
                typeof(NativeNodeIndexMaintenanceBenchmarks),
                artifacts,
                config);
        }

        var cases = prepared
            .Select(run => run.BenchmarksCases.Length)
            .ToArray();

        _output.WriteLine("Native node-index Dry artifacts: " + artifacts);

        // Act
        // WHY: One call builds the generated project once for both storage forms.
        var summaries = BenchmarkRunner.Run(prepared);

        // Assert
        Assert.Equal([2, 2], cases);
        Assert.Empty(BenchmarkSmokeResults.Incomplete(prepared, summaries));
    }

    private sealed class NativeInputs : IFilter
    {
        private readonly GraphNodeIndexStorage _storage;

        internal NativeInputs(
            GraphNodeIndexStorage storage
        )
        {
            _storage = storage;
        }

        public bool Predicate(
            BenchmarkCase benchmarkCase
        )
        {
            var parameters = benchmarkCase.Parameters.Items;

            // WHY: Run both requested storage forms while keeping the first declared population and engine.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < parameters.Count; index++)
            {
                var parameter = parameters[index];
                var expected = parameter.Name == nameof(NativeNodeIndexMaintenanceBenchmarks.Storage)
                    ? _storage
                    : parameter.Definition.Values[0];

                if (expected is IParam wrapped)
                {
                    expected = wrapped.Value;
                }

                if (!Equals(expected, parameter.Value))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
