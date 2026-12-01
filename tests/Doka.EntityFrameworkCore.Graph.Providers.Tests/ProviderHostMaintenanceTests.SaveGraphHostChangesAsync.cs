namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderHostMaintenanceTests
{
    /// <summary>Publishes changed endpoints to adjacency and invalidates versions after an actual Host save.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveGraphHostChangesAsync_ControlledHost_SaveCoordinatesOriginalsAdjacencyAndVersions(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 2));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = ProviderSeed.Writer(host);
        var oldVersion = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        var original = await host.Edges.SingleAsync(cancellationToken);
        original.Target = 4;

        // Act
        var saved = await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var reached = await ProviderSeed
            .Scope(host)
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        var currentVersion = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        var stale = await Record.ExceptionAsync(() => writer
            .Edge(11)
            .IfVersion(oldVersion)
            .WithData(ProviderGraph.EdgeData)
            .ReplaceAsync(new ProviderEdgeData("stale"), cancellationToken));

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(1, saved);
        Assert.Equal(
            4L,
            Assert.Single(reached)
                .Key);

        Assert.NotEqual(oldVersion.Export(), currentVersion.Export());
        Assert.IsType<GraphMutationRejectedException>(stale);
        Assert.True(report.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Rejects an invalid duration in the genuine Host pipeline and restores persisted graph state.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveGraphHostChangesAsync_FailedHost_SaveCompensatesOriginalAndDerivedChanges(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var original = await host.Edges.SingleAsync(cancellationToken);
        original.Duration = TimeSpan.FromTicks(-1);

        // Act
        var failure =
            await Record.ExceptionAsync(() => host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken));

        host.ChangeTracker.Clear();
        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var recovered = await ProviderSeed
            .Journey(host)
            .DepartAt(ProviderSeed.Epoch)
            .EarliestArrivalAsync(cancellationToken);

        var report = await ProviderSeed
            .Scope(host)
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(TimeSpan.FromSeconds(1), stored.Duration);
        Assert.Equal(ProviderSeed.Epoch.AddSeconds(1), recovered.Journey!.ArrivalUtc);
        Assert.True(report.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
