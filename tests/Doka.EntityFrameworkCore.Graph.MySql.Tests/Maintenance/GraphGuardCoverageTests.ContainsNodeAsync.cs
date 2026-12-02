namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    /// <summary>
    /// Isolated native CI aliases are ambiguous only when different physical principals share the scope.
    /// </summary>
    [Theory]
    [MemberData(nameof(IsolatedClaims))]
    public async Task ContainsNodeAsync_IsolatedCanonicalCollisions_UseTheSameNativePhysicalIdentityAsOrdinaryReads(
        string target,
        bool sameScope
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureCollisionGraph,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `MaintGraphs` (`Id`) VALUES (7), (99)",
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `MaintNodes` (`StorageId`, `GraphId`, `Id`, `Enabled`, `Payload`)
            VALUES (UNHEX('11111111111111111111111111111111'), 7, CONVERT(0x52C3A973756DC3A9 USING utf8mb4),
            1, 'ok')
            """,
            cancellationToken);

        await MaintenanceFixture.ExecuteAsync(
            context,
            $$"""
            INSERT INTO `OtherNodes` (`Partition`, `StorageId`, `GraphId`, `Id`, `Enabled`)
            VALUES (5, UNHEX('22222222222222222222222222222222'), {{(sameScope
                ? "7"
                : "99")}}, 'RESUME', 1)
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var graph = context
            .Graph<CollisionGraph>()
            .InGraph(7L);

        using var observation = database.Probe.Observe();

        // Act
        var ordinary = await Record.ExceptionAsync(async () =>
        {
            await graph.ContainsNodeAsync("RESUME", cancellationToken);
        });

        var report = await graph
            .Maintenance()
            .ValidateAsync(
                new GraphValidationOptions
                {
                    Areas = GraphValidationAreas.Structure,
                },
                cancellationToken);

        // Assert
        if (sameScope)
        {
            Assert.Equal(
                GraphQueryFailureReason.SourceIdentityConflict,
                Assert.IsType<GraphQueryException>(ordinary)
                    .Reason);

            Assert.False(report.IsValid);
            Assert.Contains(
                report.Findings,
                finding => finding.Code is GraphValidationCode.ReferenceIntegrity
                    && finding.Target is GraphIssueTarget<long, string, Guid>.Node);
        }
        else
        {
            Assert.Null(ordinary);
            Assert.True(report.IsValid);
        }

        Assert.Equal(GraphValidationAreas.Structure, report.ValidatedAreas);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
