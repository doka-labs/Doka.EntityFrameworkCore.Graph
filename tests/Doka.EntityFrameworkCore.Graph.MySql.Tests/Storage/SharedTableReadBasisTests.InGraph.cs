namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class SharedTableReadBasisTests
{
    /// <summary>Public maintenance acquires the declared B/P union before opening shared source reads.</summary>
    [Theory]
    [MemberData(nameof(Populations))]
    public async Task InGraph_ConfiguredPublicMaintenance_ReadsTheSameSharedDefinition(
        string target,
        bool required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, required, false, true, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var graph = context
            .Graph<SharedGraph>()
            .InGraph(7L);

        var plan = await graph.PlanRebuildAsync(cancellationToken);
        await graph.RebuildAsync(cancellationToken);
        var report = await graph.ValidateAsync(cancellationToken);
        var edge = graph
            .Mutations()
            .Edge(11L);

        var mutationSupport = edge.InspectSupport(GraphEdgeMutationOperation.Remove);
        var mutation = await Record.ExceptionAsync(() => edge.RemoveAsync(cancellationToken));
        var principalRows = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `SharedRows` WHERE `Partition`='ALPHA' AND `Storage`=101",
            cancellationToken);

        // Assert
        Assert.Equal(GraphRebuildReadiness.Ready, plan.Readiness);
        Assert.True(report.IsValid);
        Assert.Equal(GraphSupportStatus.Unsupported, mutationSupport.Status);
        Assert.NotNull(mutation);
        Assert.Equal(1L, principalRows);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "DELETE FROM `SharedRows`",
                StringComparison.OrdinalIgnoreCase));

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
