namespace Doka.EntityFrameworkCore.Graph.SafeMigrations.Tests;

/// <summary>Checks provider script contracts without mistaking script generation for migration execution.</summary>
public sealed class GraphSafeMigrationScriptTests
{
    private readonly GraphMigrationFixture _fixture;

    /// <summary>Uses isolated databases on the shared engine fixture.</summary>
    public GraphSafeMigrationScriptTests(
        GraphMigrationFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets native server script modes from the explicitly selected target set.</summary>
    public static IEnumerable<TheoryDataRow<string, bool>> Targets => TargetRows(GraphMigrationTargets.Selected());

    private static IEnumerable<TheoryDataRow<string, bool>> TargetRows(
        IReadOnlyList<string> targets
    )
    {
        // WHY: Capture target selection at property access, then emit both variants lazily in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < targets.Count; index++)
        {
            yield return new TheoryDataRow<string, bool>(targets[index], false);
            yield return new TheoryDataRow<string, bool>(targets[index], true);
        }
    }

    /// <summary>Generates server scripts while honoring SQLite's explicit script rejection contract.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task GenerateScript_SelectedProviderScriptContract_PreservesState(
        string target,
        bool idempotent
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(
            target,
            cancellationToken,
            configured => GraphSafeMigrationServices.ConfigureOptions(configured, target),
            GraphSafeMigrationServices.ConfigureDesignServices);

        var chain = await database.ScaffoldAsync(GraphMigrationStage.Current, "SafeScript", null, cancellationToken);
        await database.MigrateAsync(chain, cancellationToken);
        await database.SeedAsync(cancellationToken);
        await using var context = database.CreateContext(GraphMigrationStage.Current, chain.Assembly);
        var options = MigrationsSqlGenerationOptions.Script;

        if (idempotent)
        {
            options |= MigrationsSqlGenerationOptions.Idempotent;
        }

        var historyBefore = await database.ReadHistoryAsync(cancellationToken);
        var catalogBefore = await database.ReadCatalogAsync(cancellationToken);
        var dataBefore = await database.ReadDataAsync(cancellationToken);
        string? script = null;

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the owned context is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var exception = Record.Exception(() =>
            script = context
                .GetService<IMigrator>()
                .GenerateScript(options: options));

        var historyAfter = await database.ReadHistoryAsync(cancellationToken);
        var catalogAfter = await database.ReadCatalogAsync(cancellationToken);
        var dataAfter = await database.ReadDataAsync(cancellationToken);

        // Assert
        if (target is "sqlite" or "sqlite-memory")
        {
            Assert.IsType<NotSupportedException>(exception);
            Assert.Null(script);
        }
        else
        {
            Assert.Null(exception);
            Assert.False(string.IsNullOrWhiteSpace(script));
            Assert.Contains(chain.MigrationIds[0], script, StringComparison.Ordinal);
        }

        Assert.Equal(historyBefore, historyAfter);
        Assert.Equal(catalogBefore, catalogAfter);
        Assert.Equal(dataBefore, dataAfter);
    }

    /// <summary>Rejects unsupported SQLite scripts without changing populated state or applied history.</summary>
    [Theory]
    [InlineData(MigrationsSqlGenerationOptions.Script, "cannot express")]
    [InlineData(
        MigrationsSqlGenerationOptions.Script | MigrationsSqlGenerationOptions.Idempotent,
        "Generating idempotent scripts for migrations is not")]
    public async Task GenerateScript_SqliteScriptRejection_PreservesDatabase(
        MigrationsSqlGenerationOptions options,
        string expectedMessage
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(
            "sqlite",
            cancellationToken,
            configured => GraphSafeMigrationServices.ConfigureOptions(configured, "sqlite"),
            GraphSafeMigrationServices.ConfigureDesignServices);

        var chain = await database.ScaffoldAsync(GraphMigrationStage.Current, "SafeInitial", null, cancellationToken);
        await database.MigrateAsync(chain, cancellationToken);
        await database.SeedAsync(cancellationToken);
        await using var context = database.CreateContext(GraphMigrationStage.Current, chain.Assembly);
        var dataBefore = await database.ReadDataAsync(cancellationToken);
        var historyBefore = await database.ReadHistoryAsync(cancellationToken);
        var catalogBefore = await database.ReadCatalogAsync(cancellationToken);

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the owned context is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var exception = Record.Exception(() => context
            .GetService<IMigrator>()
            .GenerateScript(options: options));

        var dataAfter = await database.ReadDataAsync(cancellationToken);
        var historyAfter = await database.ReadHistoryAsync(cancellationToken);
        var catalogAfter = await database.ReadCatalogAsync(cancellationToken);

        // Assert
        var unsupported = Assert.IsType<NotSupportedException>(exception);
        Assert.Contains(expectedMessage, unsupported.Message, StringComparison.Ordinal);
        Assert.Equal(dataBefore, dataAfter);
        Assert.Equal(historyBefore, historyAfter);
        Assert.Equal(catalogBefore, catalogAfter);
    }
}
