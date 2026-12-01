namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphScalabilityTests
{
    /// <summary>Records actual same-session work for reads and both original-write entry points.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Load")]
    [MemberData(nameof(Cases))]
    public async Task SeedAsync_LargeGraph_ReportsNativeReadLocalMutationAndHostSave(
        string target,
        bool adjacency,
        int edges
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                GraphScalabilityWorkload.Configure(model, adjacency);
                model
                    .Entity<GraphScaleInstance>()
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<GraphScaleNode>()
                    .UseStorageEngine("InnoDB");

                model
                    .Entity<GraphScaleEdge>()
                    .UseStorageEngine("InnoDB");
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();

        await host.Database.OpenConnectionAsync(cancellationToken);
        var beforeSeed = await SnapshotAsync(host, cancellationToken);
        List<GraphScaleStage> stages = [];
        List<CompilationStage> compilationStages = [];

        // Act
        await GraphScalabilityWorkload.SeedAsync(host, edges, postgres: false, cancellationToken);
        var afterSeed = await SnapshotAsync(host, cancellationToken);
        var seedNative = afterSeed.ToDictionary(
            item => item.Key,
            item => item.Value - beforeSeed[item.Key],
            StringComparer.Ordinal);

        // WHY: The native fixture already owns the singleton compiler observer. Reuse its
        // registered database attribution instead of adding a second EF service-provider profile.
        using var compilationObservation = database.Probe.Observe();
        var completedCompilations = database.Probe.QueryCompilations;
        GraphScaleOutcome result;

        try
        {
            result = await GraphScalabilityWorkload.ExecuteAsync(
                host,
                edges,
                adjacency,
                IsolationLevel.RepeatableRead,
                callbackCancellationToken => SnapshotAsync(host, callbackCancellationToken),
                stages,
                cancellationToken,
                stage =>
                {
                    var compiled = database.Probe.QueryCompilations;
                    compilationStages.Add(
                        new CompilationStage(
                            stage.Name,
                            compiled - completedCompilations));

                    completedCompilations = compiled;
                    _output.WriteLine("GRAPH_SCALABILITY_STAGE " + JsonSerializer.Serialize(stage));
                });
        }
        catch
        {
            try
            {
                _output.WriteLine(
                    "GRAPH_SCALABILITY_FAILED "
                    + JsonSerializer.Serialize(
                        new
                        {
                            Target = target,
                            Layout = adjacency
                                ? "adjacency"
                                : "direct",
                            Edges = edges,
                            CompletedStages = stages,
                            EfQueryCompilations = compilationStages,
                        }));

                var commands = database.Probe.Commands;

                for (var index = commands.Count - 1; index >= 0; index--)
                {
                    var command = commands[index];

                    if (command.Kind == "reader"
                        && command.Sql.Contains("ScaleEdges", StringComparison.Ordinal)
                        && command.Sql.Contains("ScaleNodes", StringComparison.Ordinal))
                    {
                        _output.WriteLine("GRAPH_SCALABILITY_FAILED_SQL " + command.Sql);

                        break;
                    }
                }
            }
            catch (Exception)
            {
                // WHY: A diagnostic sink must not replace the original native execution failure.
            }

            throw;
        }

        _output.WriteLine(
            "GRAPH_SCALABILITY "
            + JsonSerializer.Serialize(
                new
                {
                    Target = target,
                    Layout = adjacency
                        ? "adjacency"
                        : "direct",
                    Edges = edges,
                    Nodes = edges + 4,
                    Shape = "same-instance foreground chain and high-degree membership star",
                    SeedNative = seedNative,
                    Stages = stages,
                    EfQueryCompilations = compilationStages,
                    EfQueryCompilationBoundary = "after authoritative seed and before execution through successive "
                        + "completed-stage callbacks; compilation counts are diagnostic, not an allocation attribution",
                    Result = result,
                    ReadWarmthBoundary = "cold-read is the first workload read after model/schema/seed/rebuild; "
                        + "it is not a cold process, EF model or server buffer cache",
                    ObservationBoundary = "same native session; status deltas include the ending SHOW probe",
                }));

        // Assert
        GraphScalabilityScenario.AssertOutcome(result, edges);
        Assert.All(stages, stage => Assert.True(stage.Native["Questions"] > 0));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
