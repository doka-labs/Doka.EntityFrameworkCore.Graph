namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCurrentPointVisibilityTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Validates the exact current page's PK points without switching to an older ordinary read view.
    /// </summary>
    [Theory]
    [MemberData(nameof(SnapshotCases))]
    public async Task ReadAsync_CurrentPointValidation_RetainsRowsCommittedAfterTheHostOrdinarySnapshot(
        string target,
        bool establishOldSnapshot
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var capture = new ReaderCommands();
        await using var context = database.CreateContext(interceptor: capture);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await ExecuteAsync(context, "INSERT INTO `NativeGraphs` (`Id`) VALUES (7)", cancellationToken);

        // WHY: MariaDB's stronger ON profile may abort the later locking read with native1020.
        // This explicit Host fixture profile isolates current-versus-ordinary visibility instead.
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(context, false, cancellationToken);
        var snapshotIsolation = await MySqlTestSessionFacts.ReadSnapshotProfileAsync(context, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        long? initial = null;

        if (establishOldSnapshot)
        {
            initial = await ScalarAsync(
                context,
                "SELECT COUNT(*) FROM `NativeNodes` WHERE `GraphId`=7",
                cancellationToken);
        }

        await using var writer = database.CreateContext();
        await writer.Database.OpenConnectionAsync(cancellationToken);
        await using var commit = await writer.Database.BeginTransactionAsync(cancellationToken);
        await ExecuteAsync(
            writer,
            """
            INSERT INTO `NativeNodes` (`StorageId`,`GraphId`,`Id`,`TenantId`,`Enabled`,`Payload`)
            VALUES (501,7,2,0,1,NULL)
            """,
            cancellationToken);

        await commit.CommitAsync(cancellationToken);
        var committed = await ScalarAsync(
            writer,
            """SELECT COUNT(*) FROM `NativeNodes` WHERE `StorageId`=501 AND `GraphId`=7 AND `Id`=2""",
            cancellationToken);

        var ordinaryBefore = await ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeNodes` WHERE `GraphId`=7",
            cancellationToken);

        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Node);
        var execution = new GraphExecutionScope(
            binding.QueryOptions with { MaxRetainedSearchStates = 2048 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        using var maintenance = await MySqlGraphWriteProtection.InspectAsync(frame, binding, 7L, cancellationToken);
        using var current = maintenance.OpenSource(source);
        MySqlGraphWriteProtection.CurrentPage? page = null;
        int? currentCount = null;
        long? nativeCurrentKey = null;
        var pointPublished = false;
        using var observation = database.Probe.Observe();
        capture.Begin();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            page = await current.ReadAsync(2, cancellationToken);
            currentCount = page?.Count;
            nativeCurrentKey = await ScalarAsync(
                context,
                "SELECT `Id` FROM `NativeNodes` WHERE `StorageId`=501 AND `GraphId`=7 LOCK IN SHARE MODE",
                cancellationToken);

            if (page is null)
            {
                throw new InvalidOperationException("The actual current native source page is absent.");
            }

            await page.EnsureNativeRelationAsync(cancellationToken);
            _ = page.NativeRelation.Query;
            pointPublished = true;
        });

        var ordinaryAfter = await ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeNodes` WHERE `GraphId`=7",
            cancellationToken);

        page?.Dispose();

        // WHY: Release current and maintenance before the following parent proof/frame finalization (if (failure is
        // null)); otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        current.Dispose();

        // WHY: Maintenance is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        maintenance.Dispose();

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, cancellationToken);
        }

        // WHY: The Act phase deliberately closes frame before _output.WriteLine( and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    phase = "actual-current-point-visibility",
                    target,
                    establishOldSnapshot,
                    snapshotIsolation,
                    initial,
                    committed,
                    ordinaryBefore,
                    currentCount,
                    nativeCurrentKey,
                    ordinaryAfter,
                    pointPublished,
                    failureType = failure?.GetType()
                        .FullName,
                    failureMessage = failure?.Message,
                    nativeNumber = failure is MySqlException native
                        ? (int?)native.Number
                        : null,
                    commands = capture.Commands,
                }));

        // Assert
        Assert.Equal(
            database.Target.IsMariaDb
                ? false
                : null,
            snapshotIsolation);

        Assert.Equal(
            IsolationLevel.RepeatableRead,
            host.GetDbTransaction()
                .IsolationLevel);

        Assert.Equal(1L, committed);
        Assert.Equal(
            establishOldSnapshot
                ? 0L
                : 1L,
            ordinaryBefore);

        Assert.Equal(ordinaryBefore, ordinaryAfter);
        Assert.Equal(
            establishOldSnapshot
                ? 0L
                : null,
            initial);

        Assert.Equal(1, currentCount);
        Assert.Equal(2L, nativeCurrentKey);
        Assert.Null(failure);
        Assert.True(pointPublished);
        Assert.Empty(binding.Descriptor.HostReadProofs);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
