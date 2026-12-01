namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeInstalledStageOracleTests
{
    /// <summary>Two absent operation ranges can block distinct actual claims in the same empty owner gap.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ClaimAsync_DistinctOperationClaimsAfterShared_EmptyGapPreparationCanDeadlock(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var clock = TestExecutionPolicy.CreateWatchdog(cancellationToken);
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        var transport = new MySqlConnectionStringBuilder(
            context.Database.GetDbConnection()
                .ConnectionString) { Pooling = false };

        await context.Database.OpenConnectionAsync(cancellationToken);
        var administrator = Assert.IsType<MySqlConnection>(context.Database.GetDbConnection());
        await ExecuteAsync(
            administrator,
            """CREATE TABLE `GapOwner` (`OperationId` BINARY(16) NOT NULL PRIMARY KEY) ENGINE=InnoDB""",
            cancellationToken);

        foreach (var rows in new[] { "GapRowsA", "GapRowsB" })
        {
            await ExecuteAsync(
                administrator,
                $$"""
                CREATE TABLE `{{rows}}` (`OperationId` BINARY(16) NOT NULL,`Sequence` BIGINT NOT NULL,
                PRIMARY KEY (`OperationId`,`Sequence`),FOREIGN KEY (`OperationId`) REFERENCES `GapOwner`
                (`OperationId`) ON DELETE CASCADE) ENGINE=InnoDB
                """,
                cancellationToken);
        }

        Assert.Equal(
            1L,
            Convert.ToInt64(
                await ScalarAsync(
                    administrator,
                    "SELECT @@innodb_deadlock_detect",
                    cancellationToken),
                CultureInfo.InvariantCulture));

        await using var first = new MySqlConnection(transport.ConnectionString);
        await using var second = new MySqlConnection(transport.ConnectionString);
        await first.OpenAsync(clock.Token);
        await second.OpenAsync(clock.Token);
        await using var firstTransaction = await first.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            clock.Token);

        await using var secondTransaction = await second.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            clock.Token);

        const string? firstKey = "00000000000000000000000000000001";
        const string? secondKey = "00000000000000000000000000000002";
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Task.WhenAll(
            PrepareGapAsync(first, firstTransaction, "GapRowsA", firstKey, clock.Token),
            PrepareGapAsync(second, secondTransaction, "GapRowsB", secondKey, clock.Token));

        // Act
        var firstClaim = ClaimAsync(first, firstTransaction, firstKey, release.Task, clock.Token);
        var secondClaim = ClaimAsync(second, secondTransaction, secondKey, release.Task, clock.Token);
        release.SetResult();
        var claims = await Task.WhenAll(firstClaim, secondClaim);
        var count = await ScalarAsync(administrator, "SELECT COUNT(*) FROM `GapOwner`", cancellationToken);

        // Assert
        Assert.Single(claims, claim => claim is { Inserted: 1, Primary: null });
        var rejected = Assert.Single(claims, claim => claim.Primary is not null);
        Assert.Equal(
            1213,
            Assert.IsType<MySqlException>(rejected.Primary)
                .Number);

        Assert.All(claims, claim => Assert.Null(claim.Cleanup));
        Assert.Equal(1L, Convert.ToInt64(count, CultureInfo.InvariantCulture));
        _output.WriteLine(
            JsonSerializer.Serialize(
                claims.Select(claim => new
                {
                    claim.Inserted,
                    error = (claim.Primary as MySqlException)?.Number,
                    cleanup = claim.Cleanup?.GetType()
                        .Name,
                })));

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
