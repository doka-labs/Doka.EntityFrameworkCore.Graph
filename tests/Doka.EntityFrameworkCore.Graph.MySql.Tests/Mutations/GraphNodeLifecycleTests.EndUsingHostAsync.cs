namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNodeLifecycleTests
{
    /// <summary>Ends the Host instance while retaining Host node resources and the outer transaction.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task EndUsingHostAsync_EndUsingHost_CoordinatesActualOwnerWithdrawalAndPreservesHostNodes(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, true, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedEdgesAsync(host, cancellationToken);
        var owner = await host
            .Set<NativeGraphInstance>()
            .SingleAsync(cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        var callbackCount = 0;

        // Act
        var receipt = await graph
            .Mutations()
            .Instance
            .EndUsingHostAsync(
                async signalCancellationToken =>
                {
                    callbackCount++;
                    host
                        .Entry(owner)
                        .Property("Alive")
                        .CurrentValue = false;

                    await host.SaveGraphHostChangesAsync(
                        host.SaveChangesAsync,
                        signalCancellationToken);
                },
                cancellationToken);

        var owners = await host
            .Set<NativeGraphInstance>()
            .CountAsync(row => EF.Property<bool>(row, "Alive"), cancellationToken);

        var resources = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(7L, receipt.Graph.Key);
        Assert.Equal(1, callbackCount);
        Assert.Equal(0, owners);
        Assert.Equal(
            1,
            await host
                .Set<NativeGraphInstance>()
                .CountAsync(cancellationToken));

        Assert.Equal(3, resources);
        Assert.Equal(0, edges);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects a claimed instance end whose callback leaves the authoritative owner valid.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task EndUsingHostAsync_EndUsingHost_RequiresActualInstanceSourceWithdrawal(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedEdgesAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .Mutations()
            .Instance
            .EndUsingHostAsync(_ => Task.CompletedTask, cancellationToken));

        var nodes = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var owners = await host
            .Set<NativeGraphInstance>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(3, nodes);
        Assert.Equal(3, edges);
        Assert.Equal(1, owners);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
