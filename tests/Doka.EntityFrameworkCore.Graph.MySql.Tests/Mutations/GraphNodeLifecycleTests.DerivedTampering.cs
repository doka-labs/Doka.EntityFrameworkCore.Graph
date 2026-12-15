namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNodeLifecycleTests
{
    /// <summary>
    /// Graph verifies its derived adjacency rows before an edge removal: intact rows let the removal complete, and
    /// rows deleted behind Graph's back reject it with the inconsistency they cause, leaving the edge in place.
    /// </summary>
    [Theory]
    [MemberData(nameof(Tamperings))]
    public async Task RemoveAsync_DerivedAdjacencyRowsDeletedBehindGraph_IsRejected(
        string target,
        string table,
        string? message
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedEdgesAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        await graph.RebuildAsync(cancellationToken);

        if (message is not null)
        {
            var statement = "SET FOREIGN_KEY_CHECKS = 0; DELETE FROM `" + table + "`; SET FOREIGN_KEY_CHECKS = 1;";
            await host.Database.ExecuteSqlRawAsync(statement, cancellationToken);
        }

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .Mutations()
            .Edge(1L, 2L)
            .RemoveAsync(cancellationToken));

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        if (message is null)
        {
            Assert.Null(failure);
            Assert.Equal(2, edges);
        }
        else
        {
            Assert.Equal(
                message,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Message);

            Assert.Equal(3, edges);
        }

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    public static TheoryData<string, string, string?> Tamperings()
    {
        var cases = new TheoryData<string, string, string?>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            cases.Add(target, "none", null);
            cases.Add(
                target,
                "Life_Generation",
                "The active adjacency generation is absent from the protected retained set.");

            cases.Add(
                target,
                "Life_SimpleArc",
                "Validated adjacency coverage is missing its complete actual original witness.");

            cases.Add(
                target,
                "Life_CompactNode",
                "Validated adjacency coverage is missing its required compact native reference.");
        }

        return cases;
    }
}
