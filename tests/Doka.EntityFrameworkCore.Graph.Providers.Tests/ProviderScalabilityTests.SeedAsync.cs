namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderScalabilityTests
{
    /// <summary>Separates authoritative setup and public rebuild from read, local-write and Host-save costs.</summary>
    [Theory(SkipTestWithoutData = true, Explicit = true)]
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
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var services = new ScaleServices();
        await using var native = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
        var failures = new FailedCommandCapture();
        await using var host = database.CreateContext<ScaleContext>(
            options =>

                // WHY: CreateContext invokes this factory synchronously before the captured owner leaves its using
                // scope.
                // ReSharper disable once AccessToDisposedClosure
                services.CreateContext(options, adjacency, failures),
            sharedConnection: native.Connection);

        await host.Database.EnsureCreatedAsync(cancellationToken);
        var nativeBeforeSeed = native.Capture();
        List<GraphScaleStage> stages = [];

        // Act
        await GraphScalabilityWorkload.SeedAsync(host, edges, postgres: true, cancellationToken);
        var seedNative = native
            .Capture()
            .Since(nativeBeforeSeed);

        GraphScaleOutcome result;

        try
        {
            result = await GraphScalabilityWorkload.ExecuteAsync(
                host,
                edges,
                adjacency,
                ProviderTarget.MutationIsolation,
                _ => Task.FromResult<IReadOnlyDictionary<string, long>>(Snapshot(native)),
                stages,
                cancellationToken,
                stage => _output.WriteLine(
                    "GRAPH_SCALABILITY_STAGE "
                    + JsonSerializer.Serialize(stage)));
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
                        }));

                _output.WriteLine("GRAPH_SCALABILITY_FAILED_SQL " + failures.LastSql);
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
                    Result = result,
                    ReadWarmthBoundary = "cold-read is the first workload read after model/schema/seed/rebuild; "
                        + "it is not a cold process, EF model or server buffer cache",
                    ObservationBoundary = "native shared-connection commands; no SQL or payload retained",
                }));

        // Assert
        GraphScalabilityScenario.AssertOutcome(result, edges);
        Assert.All(stages, stage => Assert.True(stage.Native["Starts"] > 0));
        Assert.All(stages, stage => Assert.Equal(stage.Native["Starts"], stage.Native["Stops"]));
        Assert.All(stages, stage => Assert.Equal(0L, stage.Native["Failures"]));
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
