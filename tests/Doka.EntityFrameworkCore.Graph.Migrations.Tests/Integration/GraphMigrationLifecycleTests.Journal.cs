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
        // WHY: The assertion awaits scaffolding before the database leaves this test's scope.
        // ReSharper disable once AccessToDisposedClosure
        var error = await Assert.ThrowsAsync<GraphMappingException>(() => database.ScaffoldAsync(
            GraphMigrationStage.Journal,
            "UnsupportedJournal",
            null,
            cancellationToken));

        // Assert
        Assert.Equal(GraphMappingFailureReason.NativeFacetUnsupported, error.Reason);
        Assert.Contains("MariaDB", error.Message, StringComparison.Ordinal);
        Assert.Equal(before, await database.ReadCatalogAsync(cancellationToken));
        Assert.Empty(await database.ReadHistoryAsync(cancellationToken));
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

        // Assert
        Assert.Equal(GraphMigrationTargets.IsMySql(target), writer.HasMappedChangeJournal);
        Assert.Equal(1, directCount);
        Assert.Equal(0, addedCount);
        var change = Assert.Single(removed);

        Assert.Equal(10L, change.Source.Key);
        Assert.Equal(20L, change.Target.Key);
        Assert.Equal(before, await database.ReadDataAsync(cancellationToken));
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
        var captured = await CaptureCountAsync(database, chain, cancellationToken);
        await database.MigrateAsync(chain, cancellationToken, "0");

        // Assert
        Assert.Equal(1, captured);
        Assert.Equal(0, await JournalObjectCountAsync(database, cancellationToken));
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
        var captured = await CaptureCountAsync(database, chain, cancellationToken);
        await database.MigrateAsync(chain, cancellationToken, Migration.InitialDatabase);
        var retired = await JournalObjectCountAsync(database, cancellationToken);

        // Assert
        Assert.Equal(1, captured);
        Assert.Equal(0, retired);
        Assert.Empty(await database.ReadHistoryAsync(cancellationToken));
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

        // Assert
        Assert.Equal(11, await JournalObjectCountAsync(database, cancellationToken));
        Assert.Empty(empty.UpOperations);
        Assert.Empty(empty.DownOperations);
        Assert.False(context.Database.HasPendingModelChanges());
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
        var installed = await JournalObjectCountAsync(database, cancellationToken);
        var disabled = await database.ScaffoldAsync(
            GraphMigrationStage.JournalHost,
            "DisableJournal",
            enabled,
            cancellationToken);

        await database.MigrateAsync(disabled, cancellationToken);
        var retired = await JournalObjectCountAsync(database, cancellationToken);
        await database.MigrateAsync(disabled, cancellationToken, enabled.MigrationIds[^1]);
        var restored = await CaptureCountAsync(database, enabled, cancellationToken);
        await database.MigrateAsync(enabled, cancellationToken, baseline.MigrationIds[^1]);
        var original = await JournalObjectCountAsync(database, cancellationToken);

        // Assert
        Assert.Equal(11, installed);
        Assert.Equal(0, retired);
        Assert.Equal(1, restored);
        Assert.Equal(0, original);
        Assert.Equal(before, await database.ReadDataAsync(cancellationToken));
        Assert.Equal(baseline.MigrationIds, await database.ReadHistoryAsync(cancellationToken));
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
        var upgraded = await CaptureCountAsync(database, renamed, cancellationToken);
        await database.MigrateAsync(renamed, cancellationToken, baseline.MigrationIds[^1]);
        var downgraded = await CaptureCountAsync(database, baseline, cancellationToken);

        // Assert
        Assert.Equal(1, upgraded);
        Assert.Equal(1, downgraded);
        Assert.Equal(before, await database.ReadDataAsync(cancellationToken));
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
        var captured = await CaptureCountAsync(database, current, cancellationToken);
        await database.MigrateAsync(current, cancellationToken, baseline.MigrationIds[^1]);
        var restored = await TriggerBodiesAsync(database, cancellationToken);

        // Assert
        Assert.Equal(9, original.Count);
        Assert.Equal(9, upgraded.Count);
        Assert.NotEqual(original, upgraded);
        Assert.Equal(1, captured);
        Assert.Equal(original, restored);
        Assert.Equal(data, await database.ReadDataAsync(cancellationToken));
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

    private static async Task<long> CaptureCountAsync(
        GraphMigrationDatabase database,
        GraphMigrationChain chain,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext(chain.Stage, chain.Assembly);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var writer = context
            .Graph<JournalMigrationAccess>()
            .InGraph(1L)
            .Structural()
            .Mutations();

        var delta = writer
            .ReachabilityDelta()
            .Structural()
            .IncludingCyclicSelfPairs();

        long captures = 0;

        // WHY: A correct delta alone cannot distinguish the complete fallback from journal admission.
        // ExecuteAsync awaits the callback before the transaction and context leave this scope.
        await writer
            .WithReachabilityDelta(delta)
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, innerCancellationToken) =>
                {
                    // ReSharper disable once AccessToDisposedClosure
                    captures = await context
                        .Database
                        .SqlQueryRaw<long>(
                            """
                            SELECT COUNT(*) AS Value FROM doka_graph_capture
                            WHERE owner_id = CONNECTION_ID() AND inventory = 1
                            """)
                        .SingleAsync(innerCancellationToken);
                },
                static (_, _) => Task.CompletedTask,
                cancellationToken);

        await transaction.RollbackAsync(cancellationToken);

        return captures;
    }

    private static async Task<long> JournalObjectCountAsync(
        GraphMigrationDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext(GraphMigrationStage.JournalHost);

        return await context
            .Database
            .SqlQueryRaw<long>(
                """
                SELECT (SELECT COUNT(*) FROM information_schema.TRIGGERS
                    WHERE TRIGGER_SCHEMA = DATABASE() AND TRIGGER_NAME LIKE 'doka_graph_%')
                    + (SELECT COUNT(*) FROM information_schema.TABLES
                    WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME IN ('doka_graph_capture', 'doka_graph_changes')) AS Value
                """)
            .SingleAsync(cancellationToken);
    }
}
