namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyRebuildTests
{
    /// <summary>
    /// A public rebuild initializes every participant, validates both directions and retains old generations.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ExerciseAsync_Public_RebuildInitializesAndRepairsAllRequiredGenerationsWithoutHostEntities(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            layout,
            named,
            cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var result = named
            ? await ExerciseAsync(
                context
                    .Graph<MaintenanceFixture.NamedGraph>()
                    .InGraph(7L),
                context,
                cancellationToken)
            : await ExerciseAsync(
                context
                    .Graph<MaintenanceFixture.SimpleGraph>()
                    .InGraph(7L),
                context,
                cancellationToken);

        var readers = database.Probe.OpenReaders;
        var constructions = database.Probe.HostConstructions;
        var materializations = database.Probe.HostMaterializations;

        // Assert
        Assert.False(result.BeforeValid);
        Assert.True(result.FirstValid);
        Assert.True(result.SecondValid);
        Assert.Equal(GraphRebuildReadiness.Ready, result.Readiness);
        Assert.Equal([1UL, 2UL], result.Generations);
        Assert.Equal(2UL, result.Active);
        Assert.Null(result.Target);
        Assert.Equal([1, 1], result.Coverage);
        Assert.Equal(4L, result.OriginalRows);
        Assert.Equal(5L, result.NodeRows);
        Assert.Equal(0, readers);
        Assert.Equal(0, constructions);
        Assert.Equal(0, materializations);
    }
}
