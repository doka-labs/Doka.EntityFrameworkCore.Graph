namespace Doka.Graph.Providers.Tests;

/// <summary>Checks metadata prerequisites against the actual public execution routes they describe.</summary>
public sealed class ProviderCapabilityTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderCapabilityTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Inspects without IO and executes the native routes under their declared prerequisites.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task InspectSupport_DeclaredReadWriteAndMaintenanceRoutes_ExecuteUnderTheRequiredHostScope(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        var graph = ProviderSeed.Scope(host);
        var pageRequest = new GraphPageRequest.Offset(0, 2, true);
        var cost = graph
            .WithCosts(ProviderGraph.Cost)
            .PathsBetween(1, 4);

        var signed = graph
            .WithCosts(ProviderGraph.Balance)
            .PathsBetween(1, 4);

        var setter = graph
            .Mutations()
            .Edge(11)
            .WithCosts(ProviderGraph.Cost);

        // Act
        GraphSupport[] support =
        [
            graph.Nodes.InspectSupport(SetQueryOperation.Count),
            graph
                .ReachableFrom(1)
                .InspectSupport(SetQueryOperation.List),
            graph.Nodes.InspectSupport(SetQueryOperation.Page, pageRequest),
            graph
                .PathsBetween(1, 4)
                .InspectSupport(PathQueryOperation.Shortest),
            cost.InspectSupport(),
            signed.InspectSupport(),
            setter.InspectSupport(),
            graph
                .Maintenance()
                .InspectSupport(GraphMaintenanceOperation.Validate),
        ];

        var stateAfterInspection = host.Database.GetDbConnection()
            .State;

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var nodes = await graph.Nodes.LongCountAsync(cancellationToken);
        var reached = await graph
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        var page = await graph.Nodes.ToPageAsync(pageRequest, cancellationToken);
        var path = await graph
            .PathsBetween(1, 4)
            .ShortestAsync(cancellationToken);

        var minimum = await cost.MinimumAsync(cancellationToken);
        var signedMinimum = await signed.MinimumAsync(cancellationToken);
        var changed = await setter.SetAsync(2L, cancellationToken);
        var report = await graph
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.All(
            support,
            item =>
            {
                Assert.Equal(GraphSupportStatus.Conditional, item.Status);
                Assert.NotEmpty(item.Requirements);
                Assert.All(item.Requirements, requirement => Assert.False(string.IsNullOrWhiteSpace(requirement.Code)));
            });

        Assert.Equal(ConnectionState.Closed, stateAfterInspection);
        Assert.Equal(6L, nodes);
        Assert.Equal(
            4L,
            Assert.Single(reached)
                .Key);

        Assert.Equal(6L, page.TotalCount);
        Assert.Equal(
            11L,
            Assert.Single(path.Path!)
                .Edge.Key);

        Assert.Equal(1L, minimum.Path!.Cost);
        Assert.Equal(1L, signedMinimum.Path!.Cost);
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.True(report.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Requires explicit online mapping without silently selecting the write-paused route.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task InspectSupport_UnqualifiedOnline_RebuildReportsTheSameRequirementBeforeAnyNativeExecution(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        var maintenance = ProviderSeed
            .Scope(host)
            .Maintenance();

        // Act
        var support = maintenance.InspectSupport(GraphMaintenanceOperation.PlanOnlineRebuild);
        var failure = await Record.ExceptionAsync(() => maintenance.PlanRebuildAsync(
            GraphRebuildMode.Online,
            cancellationToken));

        // Assert
        Assert.Equal(GraphSupportStatus.Unsupported, support.Status);
        Assert.Contains(
            support.Requirements,
            requirement => requirement.Code == "ExplicitOnlineRebuildMappingRequired");

        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(
            ConnectionState.Closed,
            host.Database.GetDbConnection()
                .State);

        Assert.Empty(host.ChangeTracker.Entries());
    }
}
