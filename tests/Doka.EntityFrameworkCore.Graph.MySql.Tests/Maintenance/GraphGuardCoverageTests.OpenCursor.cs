namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Preserves bounded current reads and EOF while qualifying native foreign-parent lock footprints.
    /// </summary>
    [Theory]
    [MemberData(nameof(ScopedPhysicalPageCases))]
    public async Task OpenCursor_ScopedPhysicalPages_ObserveFreshBoundsAndPreserveForeignProgress(
        string target,
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await SeedAuxiliaryScopesAsync(host, scenario is not "empty", cancellationToken);

        if (scenario is "empty")
        {
            await MaintenanceFixture.ExecuteAsync(
                host,
                """INSERT INTO `SourceControlNodes` (`Tenant`, `Id`, `Enabled`) VALUES ('ALPHA',1,1),('ALPHA',2,1)""",
                cancellationToken);
        }

        if (scenario is "short" or "batches" or "delete")
        {
            await InsertScopedEdgeAsync(host, 20, cancellationToken);
        }

        if (scenario is "batches")
        {
            await InsertScopedEdgeAsync(host, 30, cancellationToken);
            await InsertScopedEdgeAsync(host, 40, cancellationToken);
            await InsertScopedEdgeAsync(host, 50, cancellationToken);
        }

        await using var observer = GraphWriteReadBasisTests.Observer(database);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(observer, WriterSnapshotProfile.Default, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(host, typeof(SourceControlGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var tenant = source.Metadata.FindProperty(nameof(SourceControlEdge.Tenant))!;
        var id = source.Metadata.FindProperty(nameof(SourceControlEdge.Id))!;
        var locator = source.Metadata.FindPrimaryKey()!.Properties;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var observation = database.Probe.Observe();
        using var range = await MySqlGraphPhysicalSource.AcquireAsync(
            frame,
            source.Metadata,
            new Dictionary<IProperty, object?> { [tenant] = "ALPHA" },
            cancellationToken);

        await using var competitor = database.CreateContext();
        await competitor.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            competitor,
            "SET SESSION innodb_lock_wait_timeout = 1",
            cancellationToken);

        var holderId = ((MySqlConnection)host.Database.GetDbConnection()).ServerThread;
        var waiterId = ((MySqlConnection)competitor.Database.GetDbConnection()).ServerThread;
        var foreignUpdates = new ForeignUpdateObservation(competitor, observer, waiterId, holderId, target, scenario);

        // Act
        using (var cursor = range.OpenCursor(locator))
        {
            switch (scenario)
            {
                case "empty":
                    await ReadScopedPageAsync(cursor, id, 2, null, cancellationToken);
                    var absent = await Record.ExceptionAsync(() => competitor.Database.ExecuteSqlRawAsync(
                        "INSERT INTO `SourceControlEdges` (`Tenant`,`Id`,`From`,`To`) VALUES ('ALPHA',90,1,2)",
                        cancellationToken));

                    Assert.Equal(
                        1205,
                        Assert.IsType<MySqlException>(absent)
                            .Number);

                    await InsertScopedEdgeAsync(host, 10, cancellationToken);
                    await ReadScopedPageAsync(cursor, id, 2, null, cancellationToken);
                    break;
                case "batches":
                    await ReadScopedPageAsync(cursor, id, 2, [10, 20], cancellationToken);
                    await ReadScopedPageAsync(cursor, id, 2, [30, 40], cancellationToken);
                    await ReadScopedPageAsync(cursor, id, 2, [50], cancellationToken);
                    await ReadScopedPageAsync(cursor, id, 2, null, cancellationToken);
                    break;
                case "short":
                    await ReadScopedPageAsync(cursor, id, 64, [10, 20], cancellationToken);
                    await ReadScopedPageAsync(cursor, id, 64, null, cancellationToken);
                    break;
                default:
                    await ReadScopedPageAsync(cursor, id, 1, [10], cancellationToken);

                    if (scenario is "insert")
                    {
                        await InsertScopedEdgeAsync(host, 20, cancellationToken);
                        await ReadScopedPageAsync(cursor, id, 1, [20], cancellationToken);
                    }
                    else if (scenario is "delete")
                    {
                        await MaintenanceFixture.ExecuteAsync(
                            host,
                            "DELETE FROM `SourceControlEdges` WHERE `Tenant` = 'ALPHA' AND `Id` = 20",
                            cancellationToken);
                    }

                    await ReadScopedPageAsync(cursor, id, 1, null, cancellationToken);

                    if (scenario is "insert")
                    {
                        await InsertScopedEdgeAsync(host, 30, cancellationToken);
                    }

                    var beforeTerminal = database.Probe.Commands.Count;
                    await ReadScopedPageAsync(cursor, id, 1, null, cancellationToken);
                    Assert.Equal(beforeTerminal, database.Probe.Commands.Count);
                    break;
            }
        }

        using (var fresh = range.OpenCursor(locator))
        {
            await ReadScopedPageAsync(
                fresh,
                id,
                64,
                scenario switch
                {
                    "short" => [10, 20],
                    "batches" => [10, 20, 30, 40, 50],
                    "insert" => [10, 20, 30],
                    _ => [10],
                },
                cancellationToken);
        }

        var maximumReads = database.Probe.Commands.Count(command
            => command.Sql.StartsWith("SELECT `maximum`.*", StringComparison.Ordinal));

        var payloadReads = database.Probe.Commands.Count(command
            => command.Sql.StartsWith("SELECT `bounded`.*", StringComparison.Ordinal));

        var expectedMaximum = scenario switch
        {
            "batches" => 5,
            "insert" => 4,
            "empty" => 2,
            _ => 3,
        };

        var expectedPayload = scenario switch
        {
            "batches" => 4,
            "insert" => 3,
            "empty" => 1,
            _ => 2,
        };

        const string windowUpdate = """
            UPDATE `SourceControlWindows` SET `End` = DATE_ADD(`End`, INTERVAL 1 SECOND)
            WHERE `Tenant` = 'BETA' AND `StorageId` = 22
            """;

        const string parentUpdate = """
            UPDATE `SourceControlEdges` SET `From` = 2
            WHERE `Tenant` = 'BETA' AND `Id` = 10
            """;

        var windowAttempt = await ObserveForeignUpdateAsync(foreignUpdates, database, windowUpdate, cancellationToken);
        var parentAttempt = await ObserveForeignUpdateAsync(foreignUpdates, database, parentUpdate, cancellationToken);

        var nativeInsertFootprint = !database.Target.IsMariaDb && scenario is "insert";
        int? windowAfter = null;
        int? parentAfter = null;
        var sameScope = await Record.ExceptionAsync(() => competitor.Database.ExecuteSqlRawAsync(
            "UPDATE `SourceControlEdges` SET `From` = 2 WHERE `Tenant` = 'ALPHA' AND `Id` = 10",
            cancellationToken));

        _output.WriteLine(
            $"Maximum reads: {maximumReads}; payload reads: {payloadReads}; "
            + $"peak retained records: {execution.PeakRetainedRecords}.");

        // WHY: Release the captured replay/source/maintenance view before compensating or completing its frame and
        // inspecting ownership/lock results.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompensateAsync(
            new IOException("The scoped physical-page control completed."),
            CancellationToken.None);

        var ownedTransaction = host.Database.CurrentTransaction;

        if (nativeInsertFootprint)
        {
            // WHY: The independent native control proves this optimizer-selected footprint. Graph never ends
            // the Host transaction; this test explicitly releases it before verifying both foreign writes resume.
            await transaction.RollbackAsync(cancellationToken);
            windowAfter = await competitor.Database.ExecuteSqlRawAsync(windowUpdate, cancellationToken);
            parentAfter = await competitor.Database.ExecuteSqlRawAsync(parentUpdate, cancellationToken);
        }

        // Assert
        Assert.Equal(expectedMaximum, maximumReads);
        Assert.Equal(expectedPayload, payloadReads);
        Assert.Same(transaction, ownedTransaction);

        if (nativeInsertFootprint)
        {
            if (windowAttempt.Failure is null)
            {
                Assert.Null(windowAttempt.Wait);
                Assert.Equal(1, windowAttempt.Affected);
            }
            else
            {
                AssertForeignParentWait(
                    windowAttempt.Affected,
                    windowAttempt.Failure,
                    windowAttempt.Wait,
                    shared: true);
            }

            AssertForeignParentWait(parentAttempt.Affected, parentAttempt.Failure, parentAttempt.Wait, shared: false);
            Assert.Equal(1, windowAfter);
            Assert.Equal(1, parentAfter);
        }
        else
        {
            Assert.Null(windowAttempt.Failure);
            Assert.Null(parentAttempt.Failure);
            Assert.Null(windowAttempt.Wait);
            Assert.Null(parentAttempt.Wait);
            Assert.Equal(1, windowAttempt.Affected);
            Assert.Equal(1, parentAttempt.Affected);
        }

        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(sameScope)
                .Number);

        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.False(boundary.EffectsMayHaveDispatched);
    }

    private static Task InsertScopedEdgeAsync(
        NativeContext host,
        long value,
        CancellationToken cancellationToken
    ) => MaintenanceFixture.ExecuteAsync(
        host,
        $$"""
        INSERT INTO `SourceControlEdges` (`Tenant`,`Id`,`From`,`To`)
        VALUES ('ALPHA',{{value.ToString(CultureInfo.InvariantCulture)}},1,2)
        """,
        cancellationToken);

    private static async Task ReadScopedPageAsync(
        MySqlGraphPhysicalSource.Cursor cursor,
        IProperty id,
        int maximum,
        IReadOnlyList<long>? expected,
        CancellationToken cancellationToken
    )
    {
        using var page = await cursor.ReadAsync(maximum, cancellationToken);

        if (expected is null)
        {
            Assert.Null(page);
        }
        else
        {
            Assert.NotNull(page);
            Assert.Equal(
                expected,
                Enumerable
                    .Range(0, page.Count)
                    .Select(ordinal => Assert.IsType<long>(page.Value(ordinal, id))));
        }
    }

    private async Task<(int? Affected, Exception? Failure, WriterLockWaitObservation? Wait)> ObserveForeignUpdateAsync(
        ForeignUpdateObservation foreign,
        NativeDatabase database,
        string sql,
        CancellationToken cancellationToken
    )
    {
        var pending = foreign.Competitor.Database.ExecuteSqlRawAsync(sql, cancellationToken);
        WriterLockWaitObservation? wait = null;
        int? affected = null;

        while (!pending.IsCompleted)
        {
            wait = await WriterReadBasisFixture.ReadLockWaitAsync(
                foreign.Observer,
                foreign.WaiterId,
                foreign.HolderId,
                cancellationToken);

            if (wait is not null)
            {
                break;
            }
        }

        var failure = await Record.ExceptionAsync(async () => { affected = await pending; });

        _output.WriteLine(
            "Scoped physical foreign update: "
            + JsonSerializer.Serialize(
                new
                {
                    foreign.Target,
                    foreign.Scenario,
                    Sql = sql,
                    Wait = wait,
                    Error = (failure as MySqlException)?.Number,
                    Affected = affected,
                }));

        if (failure is not null)
        {
            foreach (var command in database.Probe.Commands.Where(command => command.Kind == "reader"
                && command.Sql.Contains("SourceControl", StringComparison.Ordinal)
                && command.Sql.Contains("FOR UPDATE", StringComparison.Ordinal)))
            {
                _output.WriteLine("Held scoped physical: " + command.Sql);
                _output.WriteLine("Native arguments: " + JsonSerializer.Serialize(command.Parameters));
            }
        }

        return (affected, failure, wait);
    }

    private sealed record ForeignUpdateObservation(
        NativeContext Competitor,
        WriterReadBasisContext Observer,
        long WaiterId,
        long HolderId,
        string Target,
        string Scenario
    );
}
