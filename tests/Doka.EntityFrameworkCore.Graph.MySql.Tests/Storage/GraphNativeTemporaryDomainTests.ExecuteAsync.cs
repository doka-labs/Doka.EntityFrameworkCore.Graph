namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeTemporaryDomainTests
{
    /// <summary>Rejects ALTER as a scratch-table strategy because it commits the active host transaction.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_RemovingATemporaryEnum_DefaultPreservesItsDomainButCommitsTheTransaction(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var administrator = database.CreateContext();
        await administrator.Database.OpenConnectionAsync(cancellationToken);
        await using var account = await TemporaryAccount.CreateAsync(administrator, database.Name, cancellationToken);

        // WHY: Read producer facets with actual catalog visibility; the restricted account remains
        // independently covered by OwnedTemporaryCatalogsPreserveEngineVisibilityUnderRestrictedPrivileges.
        await using var producer = database.CreateContext();
        await using var connection = new MySqlConnection(
            database.Target.IsMariaDb
                ? account.ConnectionString
                : producer.Database.GetDbConnection()
                    .ConnectionString);

        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await ExecuteAsync(
            connection,
            """
            CREATE TEMPORARY TABLE `EnumDefault` (`Value` ENUM('first','second') CHARACTER SET utf8mb4
            COLLATE utf8mb4_bin NOT NULL DEFAULT 'second') ENGINE=InnoDB
            """,
            cancellationToken,
            transaction);

        var before = await OneColumnAsync(connection, "EnumDefault", cancellationToken, transaction);
        await RequireTransactionAsync(connection, transaction, cancellationToken);

        // Act
        await ExecuteAsync(
            connection,
            "ALTER TABLE `EnumDefault` ALTER COLUMN `Value` DROP DEFAULT",
            cancellationToken,
            transaction);

        await RequireTransactionAsync(connection, transaction, cancellationToken, expectedActive: false);
        var after = await OneColumnAsync(connection, "EnumDefault", cancellationToken, transaction);
        await MySqlTestSessionFacts.RequireInertTemporaryDeclarationAsync(
            connection,
            transaction,
            "EnumDefault",
            cancellationToken);

        // Assert
        Assert.NotNull(before.Default);
        Assert.Null(after.Default);
        Assert.Equal(before.Type, after.Type);
        Assert.Equal(before.Collation, after.Collation);
        Assert.Equal("NO", after.Nullable);

        // WHY: MySQL's SHOW output renders absent temporary Extra as literal NULL, independently of native DDL.
        Assert.Equal(
            database.Target.IsMariaDb
                ? string.Empty
                : "NULL",
            after.Extra);

        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    before,
                    after,
                }));

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
