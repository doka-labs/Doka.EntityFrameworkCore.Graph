namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNodeIndexKeyOrderTests
{
    /// <summary>Reuses a session-owned encoding proof and honors cancellation before probing.</summary>
    [Fact]
    public async Task ReadSqliteEncodingAsync_EncodingProof_IsSessionScopedAndCancellationAware()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<GraphNodeIndexSourceReaderTests.PopulationContext>()
            .UseSqlite(connection, provider => provider.UseGraphs())
            .Options;

        await using var context = new GraphNodeIndexSourceReaderTests.PopulationContext(options);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var binding = GraphBinding.Create(context, typeof(GraphNodeIndexSourceReaderTests.PopulationGraph));
        await using var session = await SqliteGraphReadPlatform.Instance
            .OpenSessionAsync(binding, execution, cancellationToken);

        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphNodeIndexKeyOrder.ReadSqliteEncodingAsync(session, canceled.Token));

        var first = await GraphNodeIndexKeyOrder.ReadSqliteEncodingAsync(session, cancellationToken);
        var second = await GraphNodeIndexKeyOrder.ReadSqliteEncodingAsync(session, cancellationToken);
        var instances = await context
            .Set<GraphNodeIndexSourceReaderTests.PopulationScope>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal("UTF-8", first);
        Assert.Same(first, second);
        Assert.Equal(2, instances);
    }
}
