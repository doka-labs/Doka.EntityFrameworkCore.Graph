namespace Doka.EntityFrameworkCore.Graph.MySql.SafeMigrations.Tests;

/// <summary>Compiles real migrations and verifies durable journal ownership on both deployment paths.</summary>
public sealed class GraphJournalIntegrationTests
{
    private readonly GraphMigrationFixture _fixture;

    /// <summary>Uses the shared server with isolated databases for each scenario.</summary>
    public GraphJournalIntegrationTests(
        GraphMigrationFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Exercises both registration orders against all selected MariaDB profiles.</summary>
    public static IEnumerable<TheoryDataRow<string, bool>> Targets => AllTargets
        .Where(row => row.Data.Item1.StartsWith("mariadb", StringComparison.Ordinal));

    /// <summary>Includes the dedicated MySQL revision reached by the portable preference.</summary>
    public static IEnumerable<TheoryDataRow<string, bool>> AllTargets => GraphMigrationTargets
        .Selected()
        .Where(GraphMigrationTargets.IsMySql)
        .SelectMany(RegistrationOrders);

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(AllTargets))]
    public async Task MigrateAsync_PopulatedGraph_CapturesEffectsAndRestoresOriginalSchema(
        string target,
        bool beforeGraph
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, beforeGraph, cancellationToken);
        var baseline = await database.ScaffoldAsync(
            GraphMigrationStage.JournalHost,
            "Host",
            null,
            cancellationToken);

        await database.MigrateAsync(baseline, cancellationToken);
        await database.SeedAsync(cancellationToken);
        var before = await database.ReadDataAsync(cancellationToken);
        var chain = await database.ScaffoldAsync(
            Journal(target),
            "Install",
            baseline,
            cancellationToken);

        // Act
        await database.MigrateAsync(chain, cancellationToken);
        var installed = await JournalMigrationEvidence.JournalObjectCountAsync(database, cancellationToken);
        var captured = await JournalMigrationEvidence.CaptureCountAsync(database, chain, cancellationToken);
        await database.MigrateAsync(chain, cancellationToken, baseline.MigrationIds[^1]);

        // Assert
        Assert.Equal(11, installed);
        Assert.Equal(1, captured);
        Assert.Equal(0, await JournalMigrationEvidence.JournalObjectCountAsync(database, cancellationToken));
        Assert.Equal(before, await database.ReadDataAsync(cancellationToken));
        Assert.Equal(baseline.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task MigrateAsync_RenamedEndpoint_RebuildsInBothDirections(
        string target,
        bool beforeGraph
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, beforeGraph, cancellationToken);
        var baseline = await database.ScaffoldAsync(
            Journal(target),
            "Install",
            null,
            cancellationToken);

        await database.MigrateAsync(baseline, cancellationToken);
        await database.SeedAsync(cancellationToken);
        var before = await database.ReadDataAsync(cancellationToken);
        var chain = await database.ScaffoldAsync(
            GraphMigrationStage.RenamedJournal,
            "RenameEndpoint",
            baseline,
            cancellationToken);

        // Act
        await database.MigrateAsync(chain, cancellationToken);
        var upgraded = await JournalMigrationEvidence.CaptureCountAsync(database, chain, cancellationToken);
        await database.MigrateAsync(chain, cancellationToken, baseline.MigrationIds[^1]);
        var restored = await JournalMigrationEvidence.CaptureCountAsync(database, baseline, cancellationToken);

        // Assert
        Assert.Equal(1, upgraded);
        Assert.Equal(1, restored);
        Assert.Equal(before, await database.ReadDataAsync(cancellationToken));
        Assert.Equal(baseline.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(AllTargets))]
    public async Task MigrateAsync_DriftedGroup_RefusesRemovalWithoutDroppingAnyFurtherObjects(
        string target,
        bool beforeGraph
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, beforeGraph, cancellationToken);
        var chain = await database.ScaffoldAsync(
            Journal(target),
            "Install",
            null,
            cancellationToken);

        await database.MigrateAsync(chain, cancellationToken);
        await using var context = database.CreateContext(chain.Stage, chain.Assembly);

        // WHY: Each test owns a separate schema. Exercise partial installation and loss of ownership
        // independently, including the case where every trigger still matches the expected definition.
        if (beforeGraph)
        {
            await context.Database.ExecuteSqlRawAsync(
                "ALTER TABLE doka_graph_capture COMMENT = 'foreign'",
                cancellationToken);
        }
        else
        {
            await context.Database.ExecuteSqlRawAsync("DROP TRIGGER doka_graph_E_UPDATE", cancellationToken);
        }

        // Act
        // WHY: The exception probe awaits the entire migration before database disposal.
        // ReSharper disable once AccessToDisposedClosure
        var error = await Record.ExceptionAsync(() => database.MigrateAsync(
            chain,
            cancellationToken,
            Migration.InitialDatabase));

        // Assert
        Assert.NotNull(error);
        Assert.Contains("journal", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(
            beforeGraph ? "owner or schema mismatch" : "missing doka_graph_E_UPDATE",
            error.Message,
            StringComparison.Ordinal);
        var remaining = await JournalMigrationEvidence.JournalObjectCountAsync(database, cancellationToken);

        Assert.Equal(beforeGraph ? 11 : 10, remaining);
        Assert.Equal(chain.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(AllTargets))]
    public async Task AnalyzePendingMigrationsAsync_JournalOnly_RequiresAQualifiedHostAndVerifiesReplay(
        string target,
        bool beforeGraph
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, beforeGraph, cancellationToken);
        var baseline = await database.ScaffoldAsync(
            GraphMigrationStage.JournalHost,
            "Host",
            null,
            cancellationToken);

        await database.MigrateAsync(baseline, cancellationToken);
        var chain = await database.ScaffoldAsync(
            Journal(target),
            "Install",
            baseline,
            cancellationToken);

        await using var context = database.CreateContext(chain.Stage, chain.Assembly);
        var runner = context.GetService<ISafeMigrationRunner>();
        var options = new SafeMigrationRunOptions("graph-journal-installation");
        var operations = chain.GetMigration(context, 1).UpOperations;

        // Act
        var preflight = await runner.AnalyzePendingMigrationsAsync(context, options, cancellationToken);
        var pending = await JournalMigrationEvidence.JournalObjectCountAsync(database, cancellationToken);
        await database.MigrateAsync(chain, cancellationToken);
        var postflight = await runner.VerifyAsync(context, operations, options, cancellationToken);
        var replay = await runner.AnalyzeAsync(context, operations, options, cancellationToken);
        var connection = context.GetService<IRelationalConnection>();
        var commands = context.GetService<IMigrationsSqlGenerator>().Generate(operations, context.Model);

        // WHY: Replaying through EF's migration history alone would never invoke the guard again.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < commands.Count; index++)
        {
            await commands[index].ExecuteNonQueryAsync(connection, cancellationToken: cancellationToken);
        }

        var unchanged = await database.ScaffoldAsync(
            Journal(target),
            "NoChanges",
            chain,
            cancellationToken);

        await using var reloaded = database.CreateContext(unchanged.Stage, unchanged.Assembly);
        var empty = unchanged.GetMigration(reloaded, 2);

        // Assert
        Assert.Empty(empty.UpOperations);
        Assert.Empty(empty.DownOperations);
        Assert.Equal(0, pending);
        Assert.Equal(SafeMigrationAction.Apply, Assert.Single(preflight.Assessments).Action);
        Assert.True(Assert.Single(postflight.Assessments).PostconditionSatisfied);
        Assert.Equal(SafeMigrationAction.NoOp, Assert.Single(replay.Assessments).Action);
        Assert.Equal(chain.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
    }

    private static TheoryDataRow<string, bool>[] RegistrationOrders(
        string target
    ) => [new(target, false), new(target, true)];

    private static GraphMigrationStage Journal(
        string target
    ) => target.StartsWith("mariadb", StringComparison.Ordinal)
        ? GraphMigrationStage.Journal
        : GraphMigrationStage.PreferredJournal;

    private Task<GraphMigrationDatabase> CreateAsync(
        string target,
        bool beforeGraph,
        CancellationToken cancellationToken
    ) => _fixture.CreateAsync(
        target,
        cancellationToken,
        static options => options.UseMySqlSafeMigrations(),
        static (services, context) =>
        {
            var registration = typeof(GraphJournalIntegrationTests)
                .Assembly
                .GetCustomAttributes<DesignTimeServicesReferenceAttribute>()
                .Single(attribute => attribute.ForProvider == context.Database.ProviderName);

            var type = Type.GetType(registration.TypeName, throwOnError: true)!;
            var designServices = (IDesignTimeServices)Activator.CreateInstance(type)!;
            designServices.ConfigureDesignTimeServices(services);
        },
        beforeGraph);
}
