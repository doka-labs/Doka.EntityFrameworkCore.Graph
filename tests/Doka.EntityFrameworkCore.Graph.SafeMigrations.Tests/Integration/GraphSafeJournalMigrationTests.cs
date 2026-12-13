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
    public static IEnumerable<TheoryDataRow<string, bool>> Targets => GraphSafeMigrationLifecycleTests.Targets
        .Where(row => GraphMigrationTargets.IsMySql(row.Data.Item1));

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
        // WHY: The assertion awaits scaffolding before the database leaves this test's scope.
        // ReSharper disable once AccessToDisposedClosure
        var error = await Assert.ThrowsAsync<NotSupportedException>(() => database.ScaffoldAsync(
            target.StartsWith("mariadb", StringComparison.Ordinal)
                ? GraphMigrationStage.Journal
                : GraphMigrationStage.PreferredJournal,
            "SafeJournal",
            baseline,
            cancellationToken));

        // Assert
        Assert.Contains(nameof(SqlOperation), error.Message, StringComparison.Ordinal);
        Assert.Equal(dataBefore, await database.ReadDataAsync(cancellationToken));
        Assert.Equal(catalogBefore, await database.ReadCatalogAsync(cancellationToken));
        Assert.Equal(baseline.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
    }
}
