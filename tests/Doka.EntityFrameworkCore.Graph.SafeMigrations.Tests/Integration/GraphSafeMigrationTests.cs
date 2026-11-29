namespace Doka.EntityFrameworkCore.Graph.SafeMigrations.Tests;

/// <summary>Qualifies optional adapters through actual compiled Graph migration chains.</summary>
public sealed class GraphSafeMigrationTests
{
    private readonly GraphMigrationFixture _fixture;

    /// <summary>Uses shared engine servers and independently owned databases.</summary>
    public GraphSafeMigrationTests(
        GraphMigrationFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets explicitly selected native targets without multiplying the ordinary engine matrix.</summary>
    public static IEnumerable<TheoryDataRow<string>> Targets => GraphMigrationTargets
        .Selected()
        .Select(static target => new TheoryDataRow<string>(target));

    /// <summary>Verifies real package build assets register exactly one design service for each provider.</summary>
    [Theory]
    [InlineData("Microsoft.EntityFrameworkCore.Sqlite")]
    [InlineData("Npgsql.EntityFrameworkCore.PostgreSQL")]
    [InlineData("Microsoft.EntityFrameworkCore.SqlServer")]
    [InlineData("Doka.EntityFrameworkCore.MySql")]
    public void Where_Packages_RegisterActualDesignServices(
        string provider
    )
    {
        // Arrange
        var assembly = typeof(GraphSafeMigrationTests).Assembly;

        // Act
        var registrations = assembly
            .GetCustomAttributes<DesignTimeServicesReferenceAttribute>()
            .Where(attribute => attribute.ForProvider == provider)
            .ToArray();

        // Assert
        var registration = Assert.Single(registrations);
        var type = Type.GetType(registration.TypeName, throwOnError: true)!;
        Assert.IsType<IDesignTimeServices>(Activator.CreateInstance(type), exactMatch: false);
        Assert.Contains(
            "SafeMigrations",
            type.Assembly.GetName()
                .Name!,
            StringComparison.Ordinal);
    }

    /// <summary>Replays generated index guards independently of EF migration history.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_CompiledIndexOperations_ReplayWithoutChangingDataOrHistory(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        var chain = await database.ScaffoldAsync(GraphMigrationStage.Current, "SafeInitial", null, cancellationToken);
        await database.MigrateAsync(chain, cancellationToken);
        await database.SeedAsync(cancellationToken);
        await using var context = database.CreateContext(GraphMigrationStage.Current, chain.Assembly);
        var operations = IndexOperations(chain, context);
        var dataBefore = await database.ReadDataAsync(cancellationToken);
        var historyBefore = await database.ReadHistoryAsync(cancellationToken);
        var catalogBefore = await database.ReadCatalogAsync(cancellationToken);

        // Act
        await GraphSafeMigrationServices.ExecuteAsync(context, operations, cancellationToken);
        var dataAfter = await database.ReadDataAsync(cancellationToken);
        var historyAfter = await database.ReadHistoryAsync(cancellationToken);
        var catalogAfter = await database.ReadCatalogAsync(cancellationToken);

        // Assert
        Assert.NotEmpty(operations);
        Assert.Equal(dataBefore, dataAfter);
        Assert.Equal(historyBefore, historyAfter);
        Assert.Equal(catalogBefore, catalogAfter);
        Assert.Equal(chain.MigrationIds, historyAfter);
    }

    /// <summary>Preserves a complete Graph snapshot through the decorated scaffolder.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ScaffoldAsync_UnchangedSnapshot_ProducesEmptyUpAndDown(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        var initial = await database.ScaffoldAsync(GraphMigrationStage.Current, "SafeInitial", null, cancellationToken);

        // Act
        var unchanged = await database.ScaffoldAsync(
            GraphMigrationStage.Current,
            "SafeUnchanged",
            initial,
            cancellationToken);

        await using var context = database.CreateContext(GraphMigrationStage.Current, unchanged.Assembly);
        var migration = unchanged.GetMigration(context, 1);

        // Assert
        Assert.Empty(migration.UpOperations);
        Assert.Empty(migration.DownOperations);
        Assert.False(context.Database.HasPendingModelChanges());
    }

    /// <summary>Rejects a same-name incompatible index before replay alters Host data or history.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task AnalyzeAsync_SameNameWrongColumnIndex_FailsClosed(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        var chain = await database.ScaffoldAsync(GraphMigrationStage.Current, "SafeInitial", null, cancellationToken);
        await database.MigrateAsync(chain, cancellationToken);
        await database.SeedAsync(cancellationToken);
        await using var context = database.CreateContext(GraphMigrationStage.Current, chain.Assembly);
        var operation = IndexOperations(chain, context)
            .First(candidate => candidate.Intent is EnsureIndexIntent
            {
                Definition: { Unique: false, Name: "HostNodePayloadLookup" },
            });

        var definition = ((EnsureIndexIntent)operation.Intent).Definition;
        var table = context
            .GetService<IDesignTimeModel>()
            .Model
            .GetRelationalModel()
            .Tables
            .Single(candidate => candidate.Name == definition.Table && candidate.Schema == definition.Schema);

        var wrongColumn = table.Columns.First(column => definition.Keys.All(key => key.Column != column.Name))
            .Name;

        await GraphSafeMigrationServices.ReplaceIndexAsync(context, definition, wrongColumn, cancellationToken);
        var dataBefore = await database.ReadDataAsync(cancellationToken);
        var historyBefore = await database.ReadHistoryAsync(cancellationToken);
        var catalogBefore = await database.ReadCatalogAsync(cancellationToken);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                [operation],
                new SafeMigrationRunOptions("graph-index-drift"),
                cancellationToken);

        var exception = await Record.ExceptionAsync(() =>
            GraphSafeMigrationServices.ExecuteAsync(context, [operation], cancellationToken));

        var dataAfter = await database.ReadDataAsync(cancellationToken);
        var historyAfter = await database.ReadHistoryAsync(cancellationToken);
        var catalogAfter = await database.ReadCatalogAsync(cancellationToken);
        var repeated = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                [operation],
                new SafeMigrationRunOptions("graph-index-drift-after"),
                cancellationToken);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationObservedState.Different, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.RejectDifferent, assessment.Action);
        Assert.False(assessment.PostconditionSatisfied);
        Assert.NotNull(exception);
        Assert.Equal(
            SafeMigrationObservedState.Different,
            Assert.Single(repeated.Assessments)
                .ObservedState);

        Assert.Equal(dataBefore, dataAfter);
        Assert.Equal(historyBefore, historyAfter);
        Assert.Equal(catalogBefore, catalogAfter);
    }

    /// <summary>Composes runtime and discovered design services for an independently owned database.</summary>
    private Task<GraphMigrationDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken
    ) => _fixture.CreateAsync(
        target,
        cancellationToken,
        options => GraphSafeMigrationServices.ConfigureOptions(options, target),
        GraphSafeMigrationServices.ConfigureDesignServices);

    /// <summary>Selects actual scaffolded index intents from the compiled migration.</summary>
    private static SafeMigrationOperation[] IndexOperations(
        GraphMigrationChain chain,
        DbContext context
    ) => chain
        .GetMigration(context, 0)
        .UpOperations
        .OfType<SafeMigrationOperation>()
        .Where(operation => operation.Intent is EnsureIndexIntent)

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
