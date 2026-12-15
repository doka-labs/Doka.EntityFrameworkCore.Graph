namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphScalabilityTests
{
    /// <summary>A matching arc key never replaces the selected original's authoritative participation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CorruptAndReadAsync_DirectArcKeyCorrelation_RetainsTheCompleteOriginalOwnerWitness(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureOwnerWitness,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var before = await GraphAdjacencyReadRegressionScenario.PrepareAsync(host, cancellationToken);

        // Act
        var result = await GraphAdjacencyReadRegressionScenario.CorruptAndReadAsync(host, cancellationToken);

        // Assert
        Assert.Equal(s_expectedLong1L, before);
        Assert.Equal(1, result.Changed);
        Assert.Equal(0, result.AfterCount);
        Assert.False(result.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
