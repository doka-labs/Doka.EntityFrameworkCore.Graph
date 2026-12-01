namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderHostDependencyTests
{
    /// <summary>Leaving and reentering a source creates a fresh lifetime while preserving its Host row.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task SaveGraphHostChangesAsync_Declared_FilterDependencyRetiresAndRecreatesAnUntrackedNodeLifetime(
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
            .Node(303)
            .ReadVersionAsync(cancellationToken);

        var rule = await host.Rules.SingleAsync(row => row.Id == 33, cancellationToken);

        // Act
        rule.Enabled = false;
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        var absent = !await scope.ContainsNodeAsync(303L, cancellationToken);
        var retainedPhysical = await host
            .Nodes
            .AsNoTracking()
            .CountAsync(row => row.StorageId == 3, cancellationToken);

        var withdrawn = await scope
            .Maintenance()
            .ValidateAsync(cancellationToken);

        rule.Enabled = true;
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        var trackedNodes = host
            .ChangeTracker
            .Entries<DependencyNode>()
            .Count();

        host.ChangeTracker.Clear();
        var present = await scope.ContainsNodeAsync(303L, cancellationToken);
        var after = await writer
            .Node(303)
            .ReadVersionAsync(cancellationToken);

        var stale = await Record.ExceptionAsync(() => writer
            .Node(303)
            .IfVersion(before)
            .WithData(DependencyGraph.NodeData)
            .ReplaceAsync(new LabelValue("stale"), cancellationToken));

        var report = await scope
            .Maintenance()
            .ValidateAsync(cancellationToken);

        // Assert
        Assert.True(absent);
        Assert.Equal(1, retainedPhysical);
        Assert.True(withdrawn.IsValid);
        Assert.Equal(0, trackedNodes);
        Assert.True(present);
        Assert.NotEqual(before.Export(), after.Export());
        Assert.Equal(
            GraphMutationRejectionReason.VersionConflict,
            Assert.IsType<GraphMutationRejectedException>(stale)
                .Reason);

        Assert.True(report.IsValid);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
