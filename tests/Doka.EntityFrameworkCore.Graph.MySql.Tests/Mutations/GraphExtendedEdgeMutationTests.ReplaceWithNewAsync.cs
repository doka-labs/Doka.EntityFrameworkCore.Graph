namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphExtendedEdgeMutationTests
{
    /// <summary>Preserves the old original when the replacement fails its required endpoint check.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReplaceWithNewAsync_ReplacementFailure_RollsBackTheCompleteExchange(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """INSERT INTO `ExtendedEdges` (`Id`,`GraphId`,`FromId`,`ToId`) VALUES (80,7,1,2)""",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var edge = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations()
            .Edge(80L);

        // Act
        var failure = await Record.ExceptionAsync(() => edge.ReplaceWithNewAsync(
            new EdgeInput<long>(2, 999),
            cancellationToken));

        var actual = await host
            .Set<ExtendedEdge>()
            .Select(row => new
            {
                row.Id,
                row.FromId,
                row.ToId,
            })
            .ToListAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphReferenceException>(failure);
        var original = Assert.Single(actual);
        Assert.Equal(80, original.Id);
        Assert.Equal(1, original.FromId);
        Assert.Equal(2, original.ToId);
        Assert.NotNull(host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
