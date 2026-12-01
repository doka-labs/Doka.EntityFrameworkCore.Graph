namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    /// <summary>Installed CHECK/FK constraints reject incoherent active tuples before recovery is needed.</summary>
    [Theory]
    [MemberData(nameof(NativeMetadataConstraints))]
    public async Task ExecuteAsync_NativeMetadataConstraints_PreserveTheCompleteActiveCoverageTuple(
        string target,
        string layout,
        bool named,
        bool coverage
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            layout,
            named,
            cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await InitializeAsync(context, named, cancellationToken);
        var sql = coverage
            ? "UPDATE `Maint_Generation` SET `CoverageValidated` = 0 WHERE `S0` = 7 AND `Generation` = 1"
            : "UPDATE `Maint_Scope` SET `ActiveProof` = 0 WHERE `S0` = 7";

        // Act
        var failure = await Record.ExceptionAsync(() => MaintenanceFixture.ExecuteAsync(
            context,
            sql,
            cancellationToken));

        var active = await MaintenanceFixture.ScalarAsync(
            context,
            """SELECT COUNT(*) FROM `Maint_Scope` WHERE `S0` = 7 AND `ActiveGeneration` = 1 AND `ActiveProof` = 1""",
            cancellationToken);

        var covered = await MaintenanceFixture.ScalarAsync(
            context,
            """
            SELECT COUNT(*)
            FROM `Maint_Generation`
            WHERE `S0` = 7 AND `Generation` = 1 AND `CoverageValidated` = 1
            """,
            cancellationToken);

        // Assert
        Assert.Equal(
            coverage switch
            {
                true => 1451,
                _ when MySqlTestSessionFacts.IsMariaDb(context) => 4025,
                _ => 3819,
            },
            Assert.IsType<MySqlException>(failure)
                .Number);

        Assert.Equal(1L, active);
        Assert.Equal(1L, covered);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
