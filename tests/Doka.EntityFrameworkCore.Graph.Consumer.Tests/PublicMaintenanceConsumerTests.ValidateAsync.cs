namespace Doka.Graph.Consumer.Tests;

public sealed partial class PublicMaintenanceConsumerTests
{
    /// <summary>Previews without saving Host changes and rebuilds without committing the Host transaction.</summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task ValidateAsync_ValidationPreviewAndWritePaused_RebuildPreserveHostOwnership(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await InitializeAsync(database, cancellationToken);
        await using var host = database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = Scope(host);
        var marker = await host.Markers.SingleAsync(cancellationToken);
        marker.Value = 99;

        // WHY: A real uncommitted Host write makes an implicit commit observable after rollback;
        // the distinct tracked value independently proves Graph never calls Host SaveChanges.
        await host
            .Markers
            .Where(row => row.Id == 1)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.Value, 7), cancellationToken);

        var before = await graph
            .ReachableFrom(1L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        // Act
        var validation = await graph
            .Maintenance()
            .ValidateAsync(cancellationToken);

        var preview = await graph
            .Maintenance()
            .PlanRebuildAsync(cancellationToken);

        var afterPreview = await graph
            .ReachableFrom(1L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var receipt = await graph
            .Maintenance()
            .RebuildAsync(cancellationToken);

        var afterRebuild = await graph
            .ReachableFrom(1L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var persistedMarker = await host
            .Markers
            .AsNoTracking()
            .Select(row => row.Value)
            .SingleAsync(cancellationToken);

        var transactionRetained = ReferenceEquals(transaction, host.Database.CurrentTransaction)
            && transaction.GetDbTransaction()
                .Connection is not null;

        await transaction.RollbackAsync(cancellationToken);
        await using var fresh = database.CreateContext<MaintenanceContext>(options => new MaintenanceContext(options));
        var committedMarker = await fresh
            .Markers
            .Select(row => row.Value)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.True(validation.IsValid);
        Assert.Equal(GraphValidationAreas.AllConfigured, validation.RequestedAreas);
        Assert.Equal(
            GraphValidationAreas.Structure | GraphValidationAreas.ConfiguredDerivedStructures,
            validation.ValidatedAreas
            & (GraphValidationAreas.Structure | GraphValidationAreas.ConfiguredDerivedStructures));

        Assert.Equal(GraphRebuildMode.WritePaused, preview.Mode);
        Assert.Equal(GraphRebuildReadiness.Ready, preview.Readiness);
        Assert.Empty(preview.Blockers);
        AssertUnknownPreviewCounts(preview);
        Assert.NotEmpty(preview.Targets);
        Assert.Equal(new long[] { 2, 3 }, before.Order());
        Assert.Equal(before.Order(), afterPreview.Order());
        Assert.Equal(before.Order(), afterRebuild.Order());
        Assert.Equal(GraphRebuildMode.WritePaused, receipt.Mode);
        Assert.Equal(99, marker.Value);
        Assert.Equal(
            EntityState.Modified,
            host.Entry(marker)
                .State);

        Assert.Equal(7, persistedMarker);
        Assert.Equal(0, committedMarker);
        Assert.True(transactionRetained);
    }

    private static void AssertUnknownPreviewCounts<TGraphKey, TNodeKey, TEdgeKey>(
        GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey> preview
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        // WHY: A native preview reports explicit count accuracy without promising extra counting IO.
        // This provider returns unknown counts; actual reachability is verified independently below.
        Assert.Equal(GraphCountAccuracy.Unknown, preview.NodeCount.Accuracy);
        Assert.Null(preview.NodeCount.Value);
        Assert.Equal(GraphCountAccuracy.Unknown, preview.EdgeCount.Accuracy);
        Assert.Null(preview.EdgeCount.Value);
        Assert.Equal(GraphCountAccuracy.Unknown, preview.DerivedEntryCount.Accuracy);
        Assert.Null(preview.DerivedEntryCount.Value);
    }
}
