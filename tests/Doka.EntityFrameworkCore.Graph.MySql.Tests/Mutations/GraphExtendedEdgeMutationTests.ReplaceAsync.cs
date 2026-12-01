namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphExtendedEdgeMutationTests
{
    /// <summary>Uses native equality for no-ops and updates only the explicitly selected mapped field.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReplaceAsync_Data_ChangesUseNativeEqualityAndSelectedAssignments(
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

        // WHY: Preserve the SQL fixture's accented value while keeping its raw-string source ASCII-only.
        await host.Database.ExecuteSqlRawAsync(
            $$"""
            INSERT INTO `ExtendedEdges` (`Id`,`GraphId`,`FromId`,`ToId`,`Payload`,`Amount`)
            VALUES (80,7,1,2,'Caf{{"\u00E9"}}',9)
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var edge = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations()
            .Edge(80L)
            .WithData(s_data);

        var callbackCount = 0;
        using var observation = database.Probe.Observe();

        // Act
        var unchanged = await edge.ReplaceAsync(new Values("CAFE", 9), cancellationToken);
        var changed = await edge.UpdateAsync(
            changes =>
            {
                callbackCount++;

                return changes.Set(value => value.Amount, 12L);
            },
            cancellationToken);

        var actual = await host
            .Set<ExtendedEdge>()
            .Select(row => new
            {
                row.Payload,
                row.Amount,
            })
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Unchanged, unchanged.Outcome);
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.Equal("Caf\u00e9", actual.Payload);
        Assert.Equal(12, actual.Amount);
        Assert.Equal(1, callbackCount);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Single(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "UPDATE `ExtendedEdges`",
                StringComparison.Ordinal));
    }
}
