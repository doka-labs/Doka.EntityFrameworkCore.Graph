namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

public sealed partial class GraphMigrationLifecycleTests
{
    /// <summary>Gets the selected servers capable of running the journal's compound DDL.</summary>
    public static IEnumerable<TheoryDataRow<string>> JournalTargets => GraphMigrationTargets
        .Selected()
        .Where(target => target.StartsWith("mariadb", StringComparison.Ordinal))
        .Select(target => new TheoryDataRow<string>(target));

    /// <summary>Gets the other selected servers sharing MariaDB's EF provider.</summary>
    public static IEnumerable<TheoryDataRow<string>> MySqlJournalTargets => GraphMigrationTargets
        .Selected()
        .Where(target => target.StartsWith("mysql", StringComparison.Ordinal))
        .Select(target => new TheoryDataRow<string>(target));

    /// <summary>Rejects MariaDB-specific DDL before the shared adapter can scaffold a MySQL migration.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(MySqlJournalTargets))]
    public async Task ScaffoldAsync_MySqlJournal_RejectsUnsupportedDialectBeforeDeployment(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var before = await database.ReadCatalogAsync(cancellationToken);

        // Act
        var error = await Assert.ThrowsAsync<GraphMappingException>(() => database.ScaffoldAsync(
            GraphMigrationStage.Journal,
            "UnsupportedJournal",
            null,
            cancellationToken));

        var catalogAfterRejection = await database.ReadCatalogAsync(cancellationToken);
        var historyAfterRejection = await database.ReadHistoryAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphMappingFailureReason.NativeFacetUnsupported, error.Reason);
        Assert.Contains("MariaDB", error.Message, StringComparison.Ordinal);
        Assert.Equal(before, catalogAfterRejection);
        Assert.Empty(historyAfterRejection);
    }

    /// <summary>Runs the same host transaction, edge deletion, delta and rollback on each adapter.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task PreferChangeJournal_SameWriteAcrossProviders_PreservesEffectsAndHostRollback(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var chain = await database.ScaffoldAsync(
            GraphMigrationStage.PreferredJournal,
            "PreferredJournal",
            null,
            cancellationToken);

        await database.MigrateAsync(chain, cancellationToken);
        await database.SeedAsync(cancellationToken);
        var before = await database.ReadDataAsync(cancellationToken);
        await using var context = database.CreateContext(chain.Stage, chain.Assembly);
        var writer = context
            .Graph<JournalMigrationAccess>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        var delta = writer
            .ReachabilityDelta()
            .Structural()
            .IncludingCyclicSelfPairs();

        List<GraphReachabilityChange<long, long>> removed = [];
        var directCount = 0;
        var addedCount = 0;

        // Act
        await using (var transaction = await context.Database.BeginTransactionAsync(
            writer.RequiredIsolation,
            cancellationToken))
        {
            await writer
                .WithReachabilityDelta(delta)
                .WithDirectChanges()
                .RemoveEdgeAsync(
                    10L,
                    20L,
                    async (effects, readCancellationToken) =>
                    {
                        removed = await effects.Reachability!.Removed.ToListAsync(readCancellationToken);
                        addedCount = (await effects.Reachability.Added.ToListAsync(readCancellationToken)).Count;
                        directCount = (await effects.DirectEdges!.ToListAsync(readCancellationToken)).Count;
                    },
                    cancellationToken);

            await transaction.RollbackAsync(CancellationToken.None);
        }

        var dataAfterRollback = await database.ReadDataAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphMigrationTargets.IsMySql(target), writer.HasMappedChangeJournal);
        Assert.Equal(1, directCount);
        Assert.Equal(0, addedCount);
        var change = Assert.Single(removed);

        Assert.Equal(10L, change.Source.Key);
        Assert.Equal(20L, change.Target.Key);
        Assert.Equal(before, dataAfterRollback);
    }

    /// <summary>Proves the preferred path actually enters capture on a qualified MySQL server.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(MySqlJournalTargets))]
    public async Task PreferChangeJournal_MySql_ActivatesAndRemovesNativeCapture(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var chain = await database.ScaffoldAsync(
            GraphMigrationStage.PreferredJournal,
            "PreferredCapture",
            null,
            cancellationToken);

        await database.MigrateAsync(chain, cancellationToken);
        await database.SeedAsync(cancellationToken);

        // Act
        var captured = await JournalMigrationEvidence.CaptureCountAsync(database, chain, cancellationToken);
        await database.MigrateAsync(chain, cancellationToken, "0");
        var remainingJournalObjects = await JournalMigrationEvidence.JournalObjectCountAsync(
            database,
            cancellationToken);

        // Assert
        Assert.Equal(1, captured);
        Assert.Equal(0, remainingJournalObjects);
    }

    /// <summary>Installs the journal after its host tables and proves runtime activation inside the callback.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(JournalTargets))]
    public async Task MigrateAsync_InitialJournal_RegistersCaptureWithoutHostActivation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var chain = await database.ScaffoldAsync(
            GraphMigrationStage.Journal,
            "InitialJournal",
            null,
            cancellationToken);

        // Act
        // WHY: Initial installation and rollback must order the triggers inside the lifetime of their tables.
        await database.MigrateAsync(chain, cancellationToken);
        await database.SeedAsync(cancellationToken);
        var captured = await JournalMigrationEvidence.CaptureCountAsync(database, chain, cancellationToken);
        await database.MigrateAsync(chain, cancellationToken, Migration.InitialDatabase);
        var retired = await JournalMigrationEvidence.JournalObjectCountAsync(database, cancellationToken);
        var historyAfterRollback = await database.ReadHistoryAsync(cancellationToken);

        // Assert
        Assert.Equal(1, captured);
        Assert.Equal(0, retired);
        Assert.Empty(historyAfterRollback);
    }

    /// <summary>Keeps an installed journal stable when a subsequent scaffold has no model changes.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(JournalTargets))]
    public async Task ScaffoldAsync_UnchangedJournal_LeavesBothDirectionsEmpty(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var enabled = await database.ScaffoldAsync(
            GraphMigrationStage.Journal,
            "EnableJournal",
            null,
            cancellationToken);

        await database.MigrateAsync(enabled, cancellationToken);

        // Act
        var unchanged = await database.ScaffoldAsync(
            GraphMigrationStage.Journal,
            "UnchangedJournal",
            enabled,
            cancellationToken);

        await using var context = database.CreateContext(unchanged.Stage, unchanged.Assembly);
        var empty = unchanged.GetMigration(context, 1);
        var installedJournalObjects = await JournalMigrationEvidence.JournalObjectCountAsync(
            database,
            cancellationToken);

        var hasPendingModelChanges = context.Database.HasPendingModelChanges();

        // Assert
        Assert.Equal(11, installedJournalObjects);
        Assert.Empty(empty.UpOperations);
        Assert.Empty(empty.DownOperations);
        Assert.False(hasPendingModelChanges);
    }

    /// <summary>Preserves host rows when only the journal switch changes in a populated graph.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(JournalTargets))]
    public async Task MigrateAsync_JournalOptInAndRemoval_PreservesPopulatedHostAcrossRollback(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await database.ScaffoldAsync(
            GraphMigrationStage.JournalHost,
            "JournalHost",
            null,
            cancellationToken);

        await database.MigrateAsync(baseline, cancellationToken);
        await database.SeedAsync(cancellationToken);
        var before = await database.ReadDataAsync(cancellationToken);
        var enabled = await database.ScaffoldAsync(
            GraphMigrationStage.Journal,
            "EnableJournal",
            baseline,
            cancellationToken);

        // Act
        // WHY: Rolling back each switch must restore its exact predecessor, including the original host data.
        await database.MigrateAsync(enabled, cancellationToken);
        var installed = await JournalMigrationEvidence.JournalObjectCountAsync(database, cancellationToken);
        var disabled = await database.ScaffoldAsync(
            GraphMigrationStage.JournalHost,
            "DisableJournal",
            enabled,
            cancellationToken);

        await database.MigrateAsync(disabled, cancellationToken);
        var retired = await JournalMigrationEvidence.JournalObjectCountAsync(database, cancellationToken);
        await database.MigrateAsync(disabled, cancellationToken, enabled.MigrationIds[^1]);
        var restored = await JournalMigrationEvidence.CaptureCountAsync(database, enabled, cancellationToken);
        await database.MigrateAsync(enabled, cancellationToken, baseline.MigrationIds[^1]);
        var original = await JournalMigrationEvidence.JournalObjectCountAsync(database, cancellationToken);
        var dataAfterRollback = await database.ReadDataAsync(cancellationToken);
        var historyAfterRollback = await database.ReadHistoryAsync(cancellationToken);

        // Assert
        Assert.Equal(11, installed);
        Assert.Equal(0, retired);
        Assert.Equal(1, restored);
        Assert.Equal(0, original);
        Assert.Equal(before, dataAfterRollback);
        Assert.Equal(baseline.MigrationIds, historyAfterRollback);
    }

    /// <summary>Rebinds the triggers to physical columns on both sides of a column rename.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(JournalTargets))]
    public async Task MigrateAsync_RenamedEndpoint_RebuildsJournalAroundHostDdl(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await database.ScaffoldAsync(
            GraphMigrationStage.Journal,
            "OriginalEndpoint",
            null,
            cancellationToken);

        await database.MigrateAsync(baseline, cancellationToken);
        await database.SeedAsync(cancellationToken);
        var before = await database.ReadDataAsync(cancellationToken);
        var renamed = await database.ScaffoldAsync(
            GraphMigrationStage.RenamedJournal,
            "RenameEndpoint",
            baseline,
            cancellationToken);

        // Act
        // WHY: Renaming back must also replace the trigger bodies with their original column bindings.
        await database.MigrateAsync(renamed, cancellationToken);
        var upgraded = await JournalMigrationEvidence.CaptureCountAsync(database, renamed, cancellationToken);
        await database.MigrateAsync(renamed, cancellationToken, baseline.MigrationIds[^1]);
        var downgraded = await JournalMigrationEvidence.CaptureCountAsync(database, baseline, cancellationToken);
        var dataAfterDowngrade = await database.ReadDataAsync(cancellationToken);

        // Assert
        Assert.Equal(1, upgraded);
        Assert.Equal(1, downgraded);
        Assert.Equal(before, dataAfterDowngrade);
    }

    /// <summary>Replaces triggers at stable coordinates and restores the original bodies on Down.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(JournalTargets))]
    public async Task MigrateAsync_LegacyJournal_UpgradesAndRestoresExactTriggers(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        var baseline = await database.ScaffoldAsync(
            GraphMigrationStage.LegacyJournal,
            "LegacyJournal",
            null,
            cancellationToken);

        await database.MigrateAsync(baseline, cancellationToken);
        await database.SeedAsync(cancellationToken);
        var data = await database.ReadDataAsync(cancellationToken);
        var original = await TriggerBodiesAsync(database, cancellationToken);
        var current = await database.ScaffoldAsync(
            GraphMigrationStage.Journal,
            "CurrentJournal",
            baseline,
            cancellationToken);

        // Act
        // WHY: Rolling the upgrade back must restore the exact legacy trigger bodies it replaced.
        await database.MigrateAsync(current, cancellationToken);
        var upgraded = await TriggerBodiesAsync(database, cancellationToken);
        var captured = await JournalMigrationEvidence.CaptureCountAsync(database, current, cancellationToken);
        await database.MigrateAsync(current, cancellationToken, baseline.MigrationIds[^1]);
        var restored = await TriggerBodiesAsync(database, cancellationToken);
        var dataAfterRestore = await database.ReadDataAsync(cancellationToken);

        // Assert
        Assert.Equal(9, original.Count);
        Assert.Equal(9, upgraded.Count);
        Assert.NotEqual(original, upgraded);
        Assert.Equal(1, captured);
        Assert.Equal(original, restored);
        Assert.Equal(data, dataAfterRestore);
    }

    private static async Task<List<string>> TriggerBodiesAsync(
        GraphMigrationDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext(GraphMigrationStage.Journal);

        return await context
            .Database
            .SqlQueryRaw<string>(
                """
                SELECT CONCAT(TRIGGER_NAME, ':', ACTION_STATEMENT) AS Value
                FROM information_schema.TRIGGERS
                WHERE TRIGGER_SCHEMA = DATABASE()
                ORDER BY TRIGGER_NAME
                """)
            .ToListAsync(cancellationToken);
    }
}
