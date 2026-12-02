namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriteReadBasisTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task GetRuntimeFactsAsync_CachedNativeFacts_DoNotBypassTheFrameCancellationGuard(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), operation.Token);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        _ = await frame.GetRuntimeFactsAsync(cancellationToken);
        await operation.CancelAsync();
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => await frame.GetRuntimeFactsAsync(cancellationToken));
        var forwardCommands = database.Probe.Commands;
        await frame.CompensateAsync(error!, cancellationToken);

        // Assert
        Assert.Equal(
            operation.Token,
            Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                .CancellationToken);

        Assert.Empty(forwardCommands);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.MarkerRolledBack);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
