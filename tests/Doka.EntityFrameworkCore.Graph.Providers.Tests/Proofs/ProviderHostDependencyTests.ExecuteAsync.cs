namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderHostDependencyTests
{
    /// <summary>A principal-key change invalidates the unchanged original's token and updates its endpoint.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_DeclaredPrincipal_ChangeUpdatesAnUntrackedOriginalAndRejectsItsOldToken(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<DependencyContext>(options => new DependencyContext(options));
        await InitializeAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var scope = host
            .Graph<DependencyGraph>()
            .InGraph(1L)
            .Structural();

        var writer = scope.Mutations();
        var before = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        var principal = await host.Principals.SingleAsync(row => row.StorageId == 2, cancellationToken);
        var mutablePayloadIsKey =
            host.Model.FindEntityType(typeof(DependencyPrincipal))!.FindProperty(
                nameof(DependencyPrincipal.CanonicalId))!.IsKey();

        principal.CanonicalId = 222;
        var saved = 0;
        List<EndpointChange> changes = [];

        // Act
        var receipt = await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, currentCancellationToken) =>
                {
                    saved = await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, currentCancellationToken);
                },
                async (effects, currentCancellationToken) =>
                {
                    changes = await effects.DirectEdges!
                        .Select(change => new EndpointChange(change.Kind, change.Edge.Source, change.Edge.Target))
                        .ToListAsync(currentCancellationToken);
                },
                cancellationToken);

        var trackedOriginals = host
            .ChangeTracker
            .Entries<DependencyEdge>()
            .Count();

        host.ChangeTracker.Clear();
        var reached = await scope
            .OutgoingNeighborsOf(101L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var after = await writer
            .Edge(11)
            .ReadVersionAsync(cancellationToken);

        var stale = await Record.ExceptionAsync(() => writer
            .Edge(11)
            .IfVersion(before)
            .WithData(DependencyGraph.EdgeData)
            .ReplaceAsync(new LabelValue("stale"), cancellationToken));

        var stored = await host
            .Edges
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var report = await scope
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.Equal(1, saved);
        Assert.False(mutablePayloadIsKey);
        Assert.Equal(1L, receipt.CompletedOperationCount);
        Assert.Equal(2, changes.Count);
        Assert.Contains(new EndpointChange(GraphDirectEdgeChangeKind.Removed, 101, 202), changes);
        Assert.Contains(new EndpointChange(GraphDirectEdgeChangeKind.Added, 101, 222), changes);
        Assert.Equal(0, trackedOriginals);
        Assert.Equal(222L, Assert.Single(reached));
        Assert.NotEqual(before.Export(), after.Export());
        Assert.Equal(
            GraphMutationRejectionReason.VersionConflict,
            Assert.IsType<GraphMutationRejectedException>(stale)
                .Reason);

        AssertOriginalRowUnchanged(stored);
        Assert.True(report.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static void AssertOriginalRowUnchanged(
        DependencyEdge stored
    )
    {
        Assert.Equal(11L, stored.Id);
        Assert.Equal(1L, stored.FromStorageId);
        Assert.Equal(2L, stored.ToStorageId);
        Assert.Equal("original", stored.Label);
    }
}
