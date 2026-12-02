namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReachabilityBackendTests
{
    /// <summary>Checks physical corruption before an otherwise positive or negative boolean can escape.</summary>
    /// <param name="target">The selected MariaDB target.</param>
    /// <param name="wrongScope">Whether the dangling address exists only in another graph scope.</param>
    [Theory]
    [MemberData(nameof(IntegrityCases))]
    public async Task
        ReferenceReachabilityAsync_RealDanglingAndWrongScopeOriginals_FailIntegrityDespiteIntactFkMetadata(
            string target,
            bool wrongScope
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        var nativeForeignKeys = await AddCorruptOriginalAsync(database, wrongScope, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        var destination = wrongScope
            ? 6L
            : 4L;

        var request = scope.CreateRequest(GraphStructuralOperation.Reachability, 1, destination, false);
        var executor = (MySqlGraphQueryExecutor)request.Binding.ResolveExecutor();
        using var observation = database.Probe.Observe();

        // Act
        var referenceError = await Record.ExceptionAsync(async () =>
            await executor.ReferenceReachabilityAsync(request, cancellationToken));

        var selectedError = await Record.ExceptionAsync(async () => await scope
            .ReachabilityBetween(1, destination)
            .ExecuteAsync(cancellationToken));

        var commands = database.Probe.Commands;

        // Assert
        Assert.True(nativeForeignKeys >= 2);
        Assert.NotEmpty(context.Model.FindEntityType(typeof(NativeEdge))!.GetForeignKeys());
        Assert.Equal(
            GraphQueryFailureReason.EndpointIntegrityViolation,
            Assert.IsType<GraphQueryException>(referenceError)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.EndpointIntegrityViolation,
            Assert.IsType<GraphQueryException>(selectedError)
                .Reason);

        Assert.Contains(commands, IsRecursive);
        Assert.DoesNotContain(commands, IsTemporaryCreate);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.All(commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
