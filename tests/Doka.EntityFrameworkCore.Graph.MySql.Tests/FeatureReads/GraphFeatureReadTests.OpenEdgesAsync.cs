namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphFeatureReadTests
{
    /// <summary>Ordinary structural reads never activate mapped recurrence, window or duration reads.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task OpenEdgesAsync_StructuralEdges_DoNotReadOptionalFeatureSources(
        string target,
        bool scoped
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, scoped, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var request = Request(context);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            cancellationToken);

        await using var source = new MySqlGraphReadSource<FeatureScope, string, string>(request);
        await source.InitializeAsync(execution, cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        await using var edges = await source.OpenEdgesAsync(
            "alpha",
            GraphTraversalDirection.Forward,
            execution,
            cancellationToken);

        using var batch = await edges.ReadAsync(cancellationToken);

        // Assert
        Assert.NotNull(batch);
        Assert.Equal(24, batch.Count);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains(
                    "FeatureRules",
                    StringComparison.Ordinal)
                || command.Sql.Contains("FeatureWindows", StringComparison.Ordinal)
                || command.Sql.Contains("FeatureDurations", StringComparison.Ordinal));

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
