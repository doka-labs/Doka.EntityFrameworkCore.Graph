namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReadScopeTests
{
    [Theory]
    [MemberData(nameof(ViewCases))]
    public async Task InspectSupport_AutocommitAndReadCommitted_RejectBeforeDependentNativeWork(
        string target,
        bool readCommitted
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

        await using var context = database.CreateContext();
        await using var transaction = readCommitted
            ? await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : null;

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ReachabilityBetween(1, 3);

        using var observation = database.Probe.Observe();

        // Act
        var support = query.InspectSupport();
        var error = await Record.ExceptionAsync(() => query.ExecuteAsync(cancellationToken));

        // Assert
        Assert.Equal(GraphSupportStatus.Conditional, support.Status);
        Assert.Equal(
            GraphQueryFailureReason.IncompatibleReadView,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Empty(database.Probe.Commands);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
