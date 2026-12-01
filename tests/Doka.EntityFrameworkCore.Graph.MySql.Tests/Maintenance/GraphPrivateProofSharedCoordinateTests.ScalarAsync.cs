namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPrivateProofSharedCoordinateTests
{
    /// <summary>
    /// Demonstrates that a first-principal reverse candidate does not prove the complete native identity.
    /// </summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ScalarAsync_NativeSharedColumnOracle_RequiresBothPrincipalCorrespondences(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedAsync(context, cancellationToken);

        // Act
        var forward = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `SharedProofStorage` WHERE `GraphAddress0`=7 AND `OwnerAddress0`=10",
            cancellationToken);

        var firstReverse = await MaintenanceFixture.ScalarAsync(
            context,
            """
            SELECT COUNT(*)
            FROM `SharedProofStorage` AS p
            INNER JOIN `SharedProofNodes` AS n ON n.`Id`=2 AND n.`AltA`=p.`OwnerAddress0`
            WHERE p.`GraphAddress0`=7
            """,
            cancellationToken);

        var completeReverse = await MaintenanceFixture.ScalarAsync(
            context,
            """
            SELECT COUNT(*)
            FROM `SharedProofStorage` AS p
            INNER JOIN `SharedProofNodes` AS s ON s.`Id`=2 AND s.`AltA`=p.`OwnerAddress0`
            INNER JOIN `SharedProofNodes` AS t ON t.`Id`=1 AND t.`AltB`=p.`OwnerAddress0`
            WHERE p.`GraphAddress0`=7
            """,
            cancellationToken);

        var completeIdentity = await MaintenanceFixture.ScalarAsync(
            context,
            """
            SELECT COUNT(*)
            FROM `SharedProofStorage` AS p
            INNER JOIN `SharedProofNodes` AS s ON s.`AltA`=p.`OwnerAddress0`
            INNER JOIN `SharedProofNodes` AS t ON t.`AltB`=p.`OwnerAddress0`
            WHERE p.`GraphAddress0`=7 AND ((s.`Id`=1 AND t.`Id`=2) OR (s.`Id`=2 AND t.`Id`=1))
            """,
            cancellationToken);

        // Assert
        Assert.Equal(1L, forward);
        Assert.Equal(1L, firstReverse);
        Assert.Equal(0L, completeReverse);
        Assert.Equal(1L, completeIdentity);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
