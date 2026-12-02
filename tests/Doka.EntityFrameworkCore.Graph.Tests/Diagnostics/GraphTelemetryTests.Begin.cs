namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphTelemetryTests
{
    /// <summary>A Host sampling decision of None does not create an observation owner.</summary>
    [Fact]
    public void Begin_UnsampledTraceWithoutMetrics_CreatesNoObservation()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe(sampled: false, metrics: false);

        // Act
        using var observation = GraphOperationDiagnostics.Begin(
            GraphTelemetryOperation.Path,
            "Microsoft.EntityFrameworkCore.Sqlite");

        // Assert
        Assert.Null(observation);
        Assert.Empty(listener.Activities);
        Assert.Empty(listener.Measurements);
    }

    /// <summary>Throwing start/stop observers cannot leave an owned Activity current in the caller.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Begin_ThrowingActivityCallbacks_PreserveDirectScopeOwnership(
        bool failStarted,
        bool failStopped
    )
    {
        // Arrange
        using var host = new Activity("Host scope").Start();
        using var listener = new GraphTelemetryProbe();
        using var failing = new GraphTelemetryThrowingListener(failStarted, failStopped);

        // Act
        using var observation = GraphOperationDiagnostics.Begin(
            GraphTelemetryOperation.Path,
            "Microsoft.EntityFrameworkCore.Sqlite");

        var executing = Activity.Current;
        observation?.Complete(null);

        // WHY: Stop and dispose the observation before capturing Activity.Current to prove the Host activity is
        // restored even if listeners fail.
        // ReSharper disable once DisposeOnUsingVariable
        observation?.Dispose();
        var restored = Activity.Current;

        // Assert
        Assert.Same(
            failStarted
                ? host
                : failing.Started,
            executing);

        Assert.Same(host, restored);
        Assert.NotNull(failing.Started);
        Assert.Same(failing.Started, failing.Stopped);
        Assert.True(failing.Started.IsStopped);
        Assert.Equal(
            "completed",
            Assert
                .Single(
                    listener.Measurements,
                    item => item.Name == GraphTelemetry.OperationsInstrumentName)
                .Tags
                .Single(tag => tag.Key == "graph.outcome")
                .Value);
    }
}
