namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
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
            await InsertAsync(20, operationCancellationToken: cancellationToken);
        }

        if (scenario is "batches")
        {
            await InsertAsync(30, operationCancellationToken: cancellationToken);
            await InsertAsync(40, operationCancellationToken: cancellationToken);
            await InsertAsync(50, operationCancellationToken: cancellationToken);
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

        // Act
        using (var cursor = range.OpenCursor(locator))
        {
            switch (scenario)
            {
                case "empty":
                    await ReadAsync(cursor, 2, null, operationCancellationToken: cancellationToken);
                    var absent = await Record.ExceptionAsync(() => competitor.Database.ExecuteSqlRawAsync(
                        "INSERT INTO `SourceControlEdges` (`Tenant`,`Id`,`From`,`To`) VALUES ('ALPHA',90,1,2)",
                        cancellationToken));

                    Assert.Equal(
                        1205,
                        Assert.IsType<MySqlException>(absent)
                            .Number);

                    await InsertAsync(10, operationCancellationToken: cancellationToken);
                    await ReadAsync(cursor, 2, null, operationCancellationToken: cancellationToken);
                    break;
                case "batches":
                    await ReadAsync(cursor, 2, [10, 20], operationCancellationToken: cancellationToken);
                    await ReadAsync(cursor, 2, [30, 40], operationCancellationToken: cancellationToken);
                    await ReadAsync(cursor, 2, [50], operationCancellationToken: cancellationToken);
                    await ReadAsync(cursor, 2, null, operationCancellationToken: cancellationToken);
                    break;
                case "short":
                    await ReadAsync(cursor, 64, [10, 20], operationCancellationToken: cancellationToken);
                    await ReadAsync(cursor, 64, null, operationCancellationToken: cancellationToken);
                    break;
                default:
                    await ReadAsync(cursor, 1, [10], operationCancellationToken: cancellationToken);

                    if (scenario is "insert")
                    {
                        await InsertAsync(20, operationCancellationToken: cancellationToken);
                        await ReadAsync(cursor, 1, [20], operationCancellationToken: cancellationToken);
                    }
                    else if (scenario is "delete")
                    {
                        await MaintenanceFixture.ExecuteAsync(
                            host,
                            "DELETE FROM `SourceControlEdges` WHERE `Tenant` = 'ALPHA' AND `Id` = 20",
                            cancellationToken);
                    }

                    await ReadAsync(cursor, 1, null, operationCancellationToken: cancellationToken);

                    if (scenario is "insert")
                    {
                        await InsertAsync(30, operationCancellationToken: cancellationToken);
                    }

                    var beforeTerminal = database.Probe.Commands.Count;
                    await ReadAsync(cursor, 1, null, operationCancellationToken: cancellationToken);
                    Assert.Equal(beforeTerminal, database.Probe.Commands.Count);
                    break;
            }
        }

        using (var fresh = range.OpenCursor(locator))
        {
            await ReadAsync(
                fresh,
                64,
                scenario switch
                {
                    "short" => [10, 20],
                    "batches" => [10, 20, 30, 40, 50],
                    "insert" => [10, 20, 30],
                    _ => [10],
                },
                operationCancellationToken: cancellationToken);
        }

        var maximumReads = database.Probe.Commands.Count(command =>
            command.Sql.StartsWith("SELECT `maximum`.*", StringComparison.Ordinal));

        var payloadReads = database.Probe.Commands.Count(command =>
            command.Sql.StartsWith("SELECT `bounded`.*", StringComparison.Ordinal));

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

        var windowAttempt =
            await ObserveForeignUpdateAsync(windowUpdate, operationCancellationToken: cancellationToken);

        var parentAttempt =
            await ObserveForeignUpdateAsync(parentUpdate, operationCancellationToken: cancellationToken);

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

        Task InsertAsync(
            long value,
            CancellationToken operationCancellationToken
        ) => MaintenanceFixture.ExecuteAsync(
            host,
            $$"""
            INSERT INTO `SourceControlEdges` (`Tenant`,`Id`,`From`,`To`)
            VALUES ('ALPHA',{{value.ToString(CultureInfo.InvariantCulture)}},1,2)
            """,
            operationCancellationToken);

        async Task ReadAsync(
            MySqlGraphPhysicalSource.Cursor cursor,
            int maximum,
            IReadOnlyList<long>? expected,
            CancellationToken operationCancellationToken
        )
        {
            using var page = await cursor.ReadAsync(maximum, operationCancellationToken);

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

        async Task<(int? Affected, Exception? Failure, WriterLockWaitObservation? Wait)>
            ObserveForeignUpdateAsync(
                string sql,
                CancellationToken operationCancellationToken
            )
        {
            // WHY: Every call to this local observer is awaited before its captured native resources are disposed.
            // ReSharper disable once AccessToDisposedClosure
            var pending = competitor.Database.ExecuteSqlRawAsync(sql, operationCancellationToken);
            WriterLockWaitObservation? wait = null;
            int? affected = null;

            while (!pending.IsCompleted)
            {
                // WHY: Every call to this local observer is awaited before its captured native resources are
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                wait = await WriterReadBasisFixture.ReadLockWaitAsync(
                    observer,
                    waiterId,
                    holderId,
                    operationCancellationToken);

                if (wait is not null)
                {
                    break;
                }
            }

            var failure = await Record.ExceptionAsync(async () =>
            {
                affected = await pending;
            });

            _output.WriteLine(
                "Scoped physical foreign update: "
                + JsonSerializer.Serialize(
                    new
                    {
                        Target = target,
                        Scenario = scenario,
                        Sql = sql,
                        Wait = wait,
                        Error = (failure as MySqlException)?.Number,
                        Affected = affected,
                    }));

            if (failure is not null)
            {
                // WHY: Every call to this local observer is awaited before its captured native resources are
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                foreach (var command in database.Probe.Commands.Where(command => command.Kind == "reader"
                    && command.Sql.Contains("SourceControl", StringComparison.Ordinal)
                    && command.Sql.Contains("FOR UPDATE", StringComparison.Ordinal)))
                {
                    _output.WriteLine("Held scoped physical: " + command.Sql);
                    _output.WriteLine(
                        "Native arguments: "
                        + JsonSerializer.Serialize(command.Parameters));
                }
            }

            return (affected, failure, wait);
        }
    }
}
