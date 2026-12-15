namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphExtendedEdgeMutationTests
{
    /// <summary>Freezes reference and Host data selection in SQL before deleting exact originals.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveAsync_SelectedRemoval_AppliesReferenceAndDataPredicatesOnTheServer(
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
            """
            INSERT INTO `ExtendedEdges` (`Id`,`GraphId`,`FromId`,`ToId`,`Payload`)
            VALUES (80,7,1,2,'remove'),(81,7,1,3,'keep'),(82,7,2,3,'remove'),(83,7,1,3,'remove')
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var selection = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations()
            .EdgesWhere(edge => edge.Source == 1L)
            .WhereData<ExtendedEdge>(edge => edge.Payload == "remove");

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await selection.RemoveAsync(cancellationToken);
        var actual = await host
            .Set<ExtendedEdge>()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(2, receipt.Removed);
        Assert.Single(
            database.Probe.Commands,
            command => command.Sql.StartsWith("DELETE FROM `ExtendedEdges`", StringComparison.Ordinal));

        Assert.Equal(new long[] { 81, 82 }, actual);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
