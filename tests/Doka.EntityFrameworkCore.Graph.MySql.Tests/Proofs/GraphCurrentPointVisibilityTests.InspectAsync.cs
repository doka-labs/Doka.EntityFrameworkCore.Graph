namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCurrentPointVisibilityTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Preserves a genuine ON conflict or actual current rows, independently of ordinary visibility.</summary>
    [Theory]
    [MemberData(nameof(OnSnapshotCases))]
    public async Task InspectAsync_ExplicitOnCurrentReads_PreserveNativeConflictsAndObservedTransactionState(
        string target,
        bool establishOldSnapshot,
        bool useGraphPath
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

        // WHY: Only this fixture selects ON before BEGIN. The product must preserve the Host profile.
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(context, true, cancellationToken);
        var snapshotIsolation = await MySqlTestSessionFacts.ReadSnapshotProfileAsync(context, cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var hostIsolation = host.GetDbTransaction()
            .IsolationLevel;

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

        MySqlGraphWriteProtection.MaintenanceScope? maintenance = null;
        MySqlGraphWriteProtection.CurrentSource? current = null;
        MySqlGraphWriteProtection.CurrentPage? page = null;
        int? currentCount = null;
        long? currentKey = null;
        bool? immediateActivity = null;
        var pointPublished = false;
        var stage = "entry";
        using var observation = database.Probe.Observe();
        capture.Begin();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            if (useGraphPath)
            {
                // WHY: If the following awaited native step throws, the diagnostic must retain this last reached stage.
                // ReSharper disable once RedundantAssignment
                stage = "graph-protection";
                maintenance = await MySqlGraphWriteProtection.InspectAsync(frame, binding, 7L, cancellationToken);
                current = maintenance.OpenSource(source);
                stage = "graph-current-page";
                page = await current.ReadAsync(2, cancellationToken);
                currentCount = page?.Count;

                if (page is null)
                {
                    throw new InvalidOperationException("The ON current source returned a false missing page.");
                }

                // WHY: If the following awaited native step throws, the diagnostic must retain this last reached stage.
                // ReSharper disable once RedundantAssignment
                stage = "graph-point-validation";
                await page.EnsureNativeRelationAsync(cancellationToken);
                _ = page.NativeRelation.Query;
                pointPublished = true;
            }
            else
            {
                // WHY: This theory case owns another database/session. Its full clustered-PK
                // reference read never takes the Graph case's lock or consumes its conflict first.
                // WHY: If the following awaited native step throws, the diagnostic must retain this last reached stage.
                // ReSharper disable once RedundantAssignment
                stage = "direct-clustered-record";
                currentKey = await ScalarAsync(
                    context,
                    """
                    SELECT `Id`
                    FROM `NativeNodes` FORCE INDEX (`PRIMARY`)
                    WHERE `StorageId`=501 AND `GraphId`=7 AND `Id`=2 LOCK IN SHARE MODE
                    """,
                    cancellationToken);

                currentCount = 1;
            }

            stage = "read-completed";
        });

        // WHY: The error number supplies no activity observation. This constant native read does
        // not read InnoDB rows or establish a replacement Host snapshot after a possible abort.
        var activityFailure = await Record.ExceptionAsync(async ()
            => immediateActivity = await MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken));

        page?.Dispose();
        current?.Dispose();
        maintenance?.Dispose();
        var finishingFailure = await Record.ExceptionAsync(async () =>
        {
            if (failure is null)
            {
                await frame.CompleteAsync(cancellationToken);
            }
            else
            {
                await frame.CompensateAsync(failure, cancellationToken);
            }
        });

        var cleanup = boundary.CleanupFailures.ToArray();
        var gatesReleasedBeforeDisposal = boundary.GatesReleased;

        // WHY: The Act phase deliberately closes frame before var stillCommitted = await ScalarAsync( and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var stillCommitted = await ScalarAsync(
            writer,
            """SELECT COUNT(*) FROM `NativeNodes` WHERE `StorageId`=501 AND `GraphId`=7 AND `Id`=2""",
            cancellationToken);

        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    phase = "explicit-on-current-visibility",
                    target,
                    establishOldSnapshot,
                    useGraphPath,
                    snapshotIsolation,
                    initial,
                    committed,
                    ordinaryBefore,
                    currentCount,
                    currentKey,
                    pointPublished,
                    stage,
                    immediateActivity,
                    originalFailure = Describe(failure),
                    activityFailure = Describe(activityFailure),
                    finishingFailure = Describe(finishingFailure),
                    nativeOriginSame =
                        failure is not null && ReferenceEquals(failure, boundary.NativeCommandFailure?.Exception),
                    boundary.EntryTransactionActive,
                    boundary.FinalTransactionActive,
                    boundary.FinalIdentityVerified,
                    boundary.ProtectionEstablished,
                    boundary.MarkerCreated,
                    boundary.MarkerRolledBack,
                    boundary.MarkerReleased,
                    boundary.CompletionValidated,
                    boundary.CloseCompleted,
                    gatesReleasedBeforeDisposal,
                    boundary.GatesReleased,
                    cleanup = boundary
                        .CleanupFailures
                        .Select(Describe)
                        .ToArray(),
                    stillCommitted,
                    commands = capture.Commands,
                }));

        // Assert
        Assert.Equal(
            database.Target.IsMariaDb
                ? true
                : null,
            snapshotIsolation);

        Assert.Equal(IsolationLevel.RepeatableRead, hostIsolation);
        Assert.Equal(1L, committed);
        Assert.Equal(1L, stillCommitted);
        Assert.Equal(
            establishOldSnapshot
                ? 0L
                : 1L,
            ordinaryBefore);

        Assert.Equal(
            establishOldSnapshot
                ? 0L
                : null,
            initial);

        Assert.Null(activityFailure);
        Assert.NotNull(immediateActivity);
        Assert.Equal(immediateActivity, boundary.FinalTransactionActive);
        Assert.True(boundary.FinalIdentityVerified);
        Assert.True(boundary.EntryTransactionActive);
        Assert.Null(finishingFailure);
        Assert.False(gatesReleasedBeforeDisposal);
        Assert.True(boundary.CloseCompleted);
        Assert.True(boundary.GatesReleased);
        Assert.Equal<Exception>(cleanup, boundary.CleanupFailures);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Empty(binding.Descriptor.HostReadProofs);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);

        if (database.Target.IsMariaDb
            && !useGraphPath
            && establishOldSnapshot)
        {
            Assert.Equal(
                1020,
                Assert.IsType<MySqlException>(failure)
                    .Number);
        }

        if (failure is MySqlException { Number: 1020 } native)
        {
            Assert.True(establishOldSnapshot);
            Assert.Same(native, boundary.PrimaryFailure);
            Assert.False(pointPublished);
            Assert.False(boundary.CompletionValidated);

            if (useGraphPath)
            {
                Assert.Same(native, boundary.NativeCommandFailure?.Exception);
            }
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(1, currentCount);
            Assert.True(boundary.CompletionValidated);
            Assert.True(immediateActivity);
            Assert.Empty(cleanup);

            if (useGraphPath)
            {
                Assert.True(pointPublished);
            }
            else
            {
                Assert.Equal(2L, currentKey);
            }
        }
    }
}
