namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyIntegrationTests
{
    /// <summary>A declared but uninitialized adjacency is not an authoritative empty or direct graph.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CanReachAsync_UninitializedCoverage_RejectsEdgeReadsWithoutCreatingState(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            "native",
            false,
            cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<MaintenanceFixture.SimpleGraph>()
            .InGraph(7L)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await graph.CanReachAsync("first", "second", cancellationToken));

        var headers = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `Maint_Scope`",
            cancellationToken);

        _output.WriteLine(failure?.ToString() ?? "No failure");

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0L, headers);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>A stale activation or same-digest document mismatch is a prerequisite failure, never
    /// no-route.</summary>
    [Theory]
    [MemberData(nameof(InvalidCoverage))]
    public async Task CanReachAsync_ActualActivationAnd_CompleteDocumentAreRequired(
        string target,
        string corruption
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            "native",
            false,
            cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<MaintenanceFixture.SimpleGraph>()
            .InGraph(7L)
            .Structural();

        await graph.RebuildAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            corruption is "inactive"
                ? """
                UPDATE `Maint_Scope`
                SET `ActiveGeneration` = NULL, `ActiveShape` = NULL, `ActiveProof` = NULL WHERE `S0` = 7
                """
                : """
                UPDATE `Maint_Generation` SET `ShapeDocument` = CONCAT(X'00', SUBSTRING(`ShapeDocument`, 2))
                WHERE `S0` = 7
                """,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await graph.CanReachAsync("first", "second", cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
