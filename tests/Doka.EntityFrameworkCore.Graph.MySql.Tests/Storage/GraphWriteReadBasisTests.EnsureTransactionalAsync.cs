namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriteReadBasisTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task
        EnsureTransactionalAsync_ActualNontransactionalConsumption_IsRejectedWithoutCachingQualificationSuccess(
            string target
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var runtime = await frame.GetRuntimeFactsAsync(cancellationToken);
        var table = host.Model.FindEntityType(typeof(EngineProbe))!;
        using var observation = database.Probe.Observe();

        // Act
        var first = await Record.ExceptionAsync(async () => await runtime.EnsureTransactionalAsync(
            frame.Lease,
            execution,
            [table],
            cancellationToken));

        var second = await Record.ExceptionAsync(async () => await runtime.EnsureTransactionalAsync(
            frame.Lease,
            execution,
            [table],
            cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.IncompatibleReadView,
            Assert.IsType<GraphQueryException>(first)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.IncompatibleReadView,
            Assert.IsType<GraphQueryException>(second)
                .Reason);

        Assert.Equal(
            2,
            database.Probe.Commands.Count(command => command.Sql.Contains(
                "information_schema.TABLES",
                StringComparison.Ordinal)));

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
