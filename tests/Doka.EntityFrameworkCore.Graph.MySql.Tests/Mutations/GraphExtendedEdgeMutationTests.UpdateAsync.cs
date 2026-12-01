namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphExtendedEdgeMutationTests
{
    /// <summary>Verifies physical data after source-filter withdrawal while retaining the Host original.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task UpdateAsync_DataWithdrawal_RetainsThePhysicalOriginalAndRemovesGraphParticipation(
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
        var writer = host
            .Graph<FilteredGraph>()
            .InGraph(7L)
            .Mutations();

        // Act
        var changed = await writer
            .Edge(80L)
            .WithData(s_data)
            .UpdateAsync(
                changes => changes.Set(value => value.Amount, -1L),
                cancellationToken);

        var absent = await writer
            .Edge(80L)
            .RemoveAsync(cancellationToken);

        var actual = await host
            .Set<ExtendedEdge>()
            .Select(row => row.Amount)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.Equal(GraphRemoveOutcome.AlreadyAbsent, absent.Outcome);
        Assert.Equal(-1, actual);
        Assert.Empty(host.ChangeTracker.Entries());
    }
}
