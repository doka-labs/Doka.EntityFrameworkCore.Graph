namespace Doka.EntityFrameworkCore.Graph.MySql.Coexistence.Tests;

public sealed class GraphPagingCoexistenceTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphPagingCoexistenceTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, bool> RegistrationOrders => GraphNestedSetCoexistenceTests.RegistrationOrders;

    [Theory]
    [MemberData(nameof(RegistrationOrders))]
    public async Task NativeLongOffsetPreservesBothGraphAndNestedsetRegistrationOrders(
        string target,
        bool nestedSetFirst
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, token);
        await using var context = GraphNestedSetCoexistenceContext.Create(database, nestedSetFirst);
        await context.Database.EnsureCreatedAsync(token);
        context.Add(new NativeGraphInstance { Id = 7 });
        context.AddRange(
            new NativeNode
            {
                GraphId = 7,
                Id = 1,
            },
            new NativeNode
            {
                GraphId = 7,
                Id = 2,
            });

        await context.SaveChangesAsync(token);
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            token);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .Nodes
            .Select(node => node.Key);

        using var observation = database.Probe.Observe();

        // Act
        var page = await query.ToPageAsync(new GraphPageRequest.Offset(long.MaxValue, 2, true), token);

        // Assert
        Assert.Empty(page.Items);
        Assert.Equal(2, page.TotalCount);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("OFFSET", StringComparison.Ordinal)
                && command.Parameters.Any(parameter => parameter.Value is long value && value == long.MaxValue));

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "doka-graph-long-offset-1",
                StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
