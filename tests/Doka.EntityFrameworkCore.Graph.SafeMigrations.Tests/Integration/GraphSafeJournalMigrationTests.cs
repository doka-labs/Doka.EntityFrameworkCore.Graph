namespace Doka.EntityFrameworkCore.Graph.SafeMigrations.Tests;

/// <summary>Verifies the real adapter's explicit boundary for journal SQL in either registration order.</summary>
public sealed class GraphSafeJournalMigrationTests
{
    private readonly GraphMigrationFixture _fixture;

    /// <summary>Receives the shared migration fixture.</summary>
    /// <param name="fixture">The running assembly's database owner.</param>
    public GraphSafeJournalMigrationTests(
        GraphMigrationFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets both registration orders for each selected MariaDB or MySQL server.</summary>
    public static IEnumerable<TheoryDataRow<string, bool>> Targets
        => GraphSafeMigrationLifecycleTests.Targets.Where(row => GraphMigrationTargets.IsMySql(row.Data.Item1));

    /// <summary>Rejects unguarded SQL while leaving the already applied SafeMigrations baseline intact.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ScaffoldAsync_JournalSql_RejectsUnsupportedOperationsBeforeDeployment(
        string target,
        bool configureBeforeGraph
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(
            target,
            cancellationToken,
            options => GraphSafeMigrationServices.ConfigureOptions(options, target),
            GraphSafeMigrationServices.ConfigureDesignServices,
            configureBeforeGraph);

        var baseline = await database.ScaffoldAsync(
            GraphMigrationStage.JournalHost,
            "SafeJournalHost",
            null,
            cancellationToken);

        await database.MigrateAsync(baseline, cancellationToken);
        await database.SeedAsync(cancellationToken);
        var dataBefore = await database.ReadDataAsync(cancellationToken);
        var catalogBefore = await database.ReadCatalogAsync(cancellationToken);

        // Act
        var error = await Assert.ThrowsAsync<NotSupportedException>(() => database.ScaffoldAsync(
            target.StartsWith("mariadb", StringComparison.Ordinal)
                ? GraphMigrationStage.Journal
                : GraphMigrationStage.PreferredJournal,
            "SafeJournal",
            baseline,
            cancellationToken));

        var dataAfterRejection = await database.ReadDataAsync(cancellationToken);
        var catalogAfterRejection = await database.ReadCatalogAsync(cancellationToken);
        var historyAfterRejection = await database.ReadHistoryAsync(cancellationToken);

        // Assert
        Assert.Contains(nameof(SqlOperation), error.Message, StringComparison.Ordinal);
        Assert.Equal(dataBefore, dataAfterRejection);
        Assert.Equal(catalogBefore, catalogAfterRejection);
        Assert.Equal(baseline.MigrationIds, historyAfterRejection);
    }
}
