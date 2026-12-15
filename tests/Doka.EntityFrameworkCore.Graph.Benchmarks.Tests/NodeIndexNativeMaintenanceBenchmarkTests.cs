namespace Doka.EntityFrameworkCore.Graph.Benchmarks.Tests;

/// <summary>Qualifies EF maintenance of the native node-index workload outside measurement.</summary>
public sealed class NodeIndexNativeMaintenanceBenchmarkTests
{
    /// <summary>Matches the actual generated harness Action contract, which BDN discovery does not validate.</summary>
    [Fact]
    public void Where_IterationCallbacks_UseSynchronousActionSignatures()
    {
        // Arrange
        var type = typeof(NativeNodeIndexMaintenanceBenchmarks);

        // Act
        var callbacks = type
            .GetMethods()
            .Where(method => method.IsDefined(typeof(IterationSetupAttribute))
                || method.IsDefined(typeof(IterationCleanupAttribute)))
            .ToArray();

        // Assert
        Assert.Equal(2, callbacks.Length);
        Assert.All(
            callbacks,
            method =>
            {
                Assert.Equal(typeof(void), method.ReturnType);
                Assert.Empty(method.GetParameters());
            });
    }

    /// <summary>Both context representations preserve host values and record real maintenance work.</summary>
    [Theory]
    [InlineData(GraphNodeIndexStorage.Process, "Ordered")]
    [InlineData(GraphNodeIndexStorage.Process, "Kd")]
    [InlineData(GraphNodeIndexStorage.Process, "Both")]
    [InlineData(GraphNodeIndexStorage.Database, "Ordered")]
    [InlineData(GraphNodeIndexStorage.Database, "Kd")]
    [InlineData(GraphNodeIndexStorage.Database, "Both")]
    public async Task SetupReferenceAsync_FunctionalQualification_UsesActualEfSaves(
        GraphNodeIndexStorage storage,
        string indexes
    )
    {
        // Arrange
        var reference = new NativeNodeIndexMaintenanceBenchmarks
        {
            Engine = "sqlite",
            Nodes = 31,
            Storage = storage,
            Indexes = indexes,
        };

        var candidate = new NativeNodeIndexMaintenanceBenchmarks
        {
            Engine = "sqlite",
            Nodes = 31,
            Storage = storage,
            Indexes = indexes,
        };

        try
        {
            // Act
            await reference.SetupReferenceAsync();
            await candidate.SetupCandidateAsync();

            // Assert
            var baseline = Assert.IsType<NativeMaintenanceQualification>(reference.Qualification);
            var indexed = Assert.IsType<NativeMaintenanceQualification>(candidate.Qualification);
            Assert.Equal(1, baseline.SavedRows);
            Assert.Equal(1, indexed.SavedRows);
            Assert.Equal(30, baseline.ActiveRows);
            Assert.Equal(30, indexed.ActiveRows);
            Assert.True(baseline.Valid);
            Assert.True(indexed.Valid);
            Assert.True(baseline.InterceptedCommands > 0);
            Assert.True(indexed.InterceptedCommands > 0);
            Assert.Null(baseline.DriverExecuteActivities);
            Assert.Null(indexed.DriverExecuteActivities);
            Assert.Equal(0, baseline.PeakRetained);
            Assert.True(indexed.PeakRetained > 0);
            Assert.Equal(0, baseline.ExaminedWork);
            Assert.True(indexed.ExaminedWork > 0);
            Assert.Equal(0, baseline.RemainingRetained);
            Assert.Equal(0, indexed.RemainingRetained);
        }
        finally
        {
            await candidate.CleanupAsync();
            await reference.CleanupAsync();
        }
    }
}
