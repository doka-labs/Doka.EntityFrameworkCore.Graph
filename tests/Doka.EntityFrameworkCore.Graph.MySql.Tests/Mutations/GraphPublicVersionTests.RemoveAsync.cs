namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPublicVersionTests
{
    /// <summary>Resolves split proof owners and binds surviving Host nodes to the actual instance lifetime.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveAsync_SplitInstanceProofs_AdvanceAndRejectOldNodeTokensAfterEndAndReinitialization(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, mapped: false, splitInstance: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            host,
            "INSERT INTO `VersionInstances` (`Id`) VALUES (7)",
            cancellationToken);

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural();

        var initialized = await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var writer = graph.Mutations();
        var before = await writer.ReadVersionAsync(cancellationToken);
        var nodeBefore = await writer
            .Node("Alpha")
            .ReadVersionAsync(cancellationToken);

        // Act
        await writer
            .Edge(Key())
            .RemoveAsync(cancellationToken);

        var afterEdgeChange = await writer.ReadVersionAsync(cancellationToken);
        await writer.Instance.EndUsingHostAsync(
            async callbackCancellationToken =>
                await host.Database.ExecuteSqlRawAsync(
                    "UPDATE `VersionInstances` SET `Active` = 0 WHERE `Id` = 7",
                    callbackCancellationToken),
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `VersionInstances` SET `Active` = 1 WHERE `Id` = 7",
            cancellationToken);

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var nodeAfter = await writer
            .Node("Alpha")
            .ReadVersionAsync(cancellationToken);

        var stale = await Record.ExceptionAsync(() => writer
            .Node("Alpha")
            .IfVersion(nodeBefore)
            .EnsureAsync(cancellationToken));

        // Assert
        Assert.Equal(5L, initialized.InitializedOwners.Value);
        Assert.NotEqual(before.State.Version.Entity, before.State.Incarnation.Entity);
        Assert.NotEqual(before.State.Version.Value, afterEdgeChange.State.Version.Value);
        Assert.Equal(before.State.Incarnation.Value, afterEdgeChange.State.Incarnation.Value);
        Assert.Equal(nodeBefore.State.Version.Value, nodeAfter.State.Version.Value);
        Assert.Equal(nodeBefore.State.Incarnation.Value, nodeAfter.State.Incarnation.Value);
        Assert.NotEqual(nodeBefore.State.InstanceIncarnation!.Value, nodeAfter.State.InstanceIncarnation!.Value);
        Assert.IsType<GraphMutationRejectedException>(stale);
        Assert.Equal(
            2,
            await host
                .Set<VersionNode>()
                .CountAsync(cancellationToken));

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
