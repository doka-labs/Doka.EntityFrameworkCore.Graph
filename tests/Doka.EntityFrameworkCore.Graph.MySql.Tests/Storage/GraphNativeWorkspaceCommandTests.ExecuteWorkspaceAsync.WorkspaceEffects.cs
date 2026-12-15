namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeWorkspaceCommandTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Keeps original affected counts and genuine ownership through Host faults and cancellation.</summary>
    [Theory]
    [MemberData(nameof(Schedules))]
    public async Task ExecuteWorkspaceAsync_WorkspaceEffects_RequireOriginalNativeCompletionAndIndependentCleanup(
        string target,
        string schedule
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var cleanupClock = TestExecutionPolicy.CreateCleanupWatchdog();
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var name = "WorkspaceReceipt_"
            + Guid
                .NewGuid()
                .ToString("N");

        var fault = new WorkspaceFault(name, schedule, operation);
        await using var context = database.CreateContext(interceptor: fault);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (7)",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            operation.Token);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        await ProtectAsync(frame, cancellationToken);
        var mapping =
            context.Model.FindEntityType(typeof(NativeGraphInstance))!.FindProperty(nameof(NativeGraphInstance.Id))!
                .GetRelationalTypeMapping();

        var input = MySqlGraphCommand.NativeParameter("value", mapping, 17L, false);
        List<int> completions = [];
        var owned = false;
        int? createCount = null;
        int? insertCount = null;
        int? dropCount = null;
        using var observation = database.Probe.Observe();
        fault.Armed = true;

        // Act
        var primary = await Record.ExceptionAsync(async () =>
        {
            createCount = await MySqlGraphCommand.ExecuteWorkspaceAsync(
                frame,
                CreateSql(name),
                null,
                count =>
                {
                    completions.Add(count);
                    owned = true;
                },
                operation.Token);

            insertCount = await MySqlGraphCommand.ExecuteWorkspaceAsync(
                frame,
                $$"""INSERT INTO `{{name}}` (`Value`) VALUES (@value)""",
                [input],
                completions.Add,
                operation.Token);
        });

        var rows = await CountAsync(context, name, cancellationToken);
        long? sum = rows is null
            ? null
            : await SumAsync(context, name, cancellationToken);

        Exception? cleanup = null;
        long? rowsAfterRejectedDrop = null;
        Exception? rescue = null;

        if (owned)
        {
            cleanup = await Record.ExceptionAsync(async ()
                => dropCount = await MySqlGraphCommand.ExecuteCleanupAsync(
                    frame.Lease,
                    DropSql(name),
                    null,
                    cleanupClock.Token));

            if (cleanup is not null)
            {
                rowsAfterRejectedDrop = await CountAsync(context, name, cancellationToken);
                fault.Armed = false;
                rescue = await Record.ExceptionAsync(async ()
                    => await MySqlGraphCommand.ExecuteCleanupAsync(
                        frame.Lease,
                        DropSql(name),
                        null,
                        cleanupClock.Token));
            }
        }

        fault.Armed = false;
        var remaining = await CountAsync(context, name, cancellationToken);
        var failure = primary ?? cleanup;

        if (primary is not null
            && cleanup is not null)
        {
            failure = MySqlGraphMutationCleanup.Append(boundary, primary, cleanup);
        }

        if (failure is null)
        {
            await frame.CompleteAsync(cancellationToken);
        }
        else
        {
            await frame.CompensateAsync(failure, CancellationToken.None);
        }

        // WHY: The Act phase deliberately closes frame before var live = await ScalarAsync(context, "SELECT 1",
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var live = await ScalarAsync(context, "SELECT 1", cancellationToken);

        // Assert
        Assert.Null(rescue);
        Assert.Null(remaining);
        Assert.Equal(1L, live);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.True(boundary.HasQualifiedRollbackMarker);
        Assert.True(boundary.EffectsMayHaveDispatched);
        Assert.True(boundary.GatesReleased);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());

        if (schedule is "suppress-create")
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(primary)
                    .Reason);

            Assert.False(owned);
            Assert.Empty(completions);
            Assert.Null(rows);
            Assert.Null(cleanup);
            Assert.Equal(0, fault.NativeExecutions);
            Assert.Equal(0, fault.DropAttempts);
        }
        else
        {
            Assert.True(owned);
            Assert.Equal(
                schedule is "throw-create" or "cancel-create" or "primary-cleanup" or "mutate-insert"
                    ? s_expectedInt0
                    : s_expectedInt01,
                completions);

            Assert.Equal(
                schedule is "throw-create" or "cancel-create" or "primary-cleanup" or "mutate-insert"
                    ? 0L
                    : 1L,
                rows);

            Assert.Equal(
                schedule is "throw-create" or "cancel-create" or "primary-cleanup" or "mutate-insert"
                    ? 0L
                    : 17L,
                sum);

            switch (schedule)
            {
                case "throw-create":
                    Assert.Same(fault.Primary, primary);
                    Assert.Null(cleanup);
                    Assert.Equal(0, dropCount);

                    break;
                case "cancel-create":
                    Assert.Equal(
                        operation.Token,
                        Assert.IsType<OperationCanceledException>(primary, exactMatch: false)
                            .CancellationToken);

                    Assert.Null(cleanup);
                    Assert.Equal(0, dropCount);

                    break;
                case "mutate-insert":
                    Assert.Equal(
                        GraphMutationRejectionReason.StateInvariantViolation,
                        Assert.IsType<GraphMutationRejectedException>(primary)
                            .Reason);

                    Assert.Equal(1, fault.Mutations);
                    Assert.Null(cleanup);
                    Assert.Equal(0, dropCount);

                    break;
                case "suppress-drop":
                    Assert.Null(primary);
                    Assert.Equal(
                        GraphMutationRejectionReason.StateInvariantViolation,
                        Assert.IsType<GraphMutationRejectedException>(cleanup)
                            .Reason);

                    Assert.Equal(1L, rowsAfterRejectedDrop);

                    break;
                case "primary-cleanup":
                    Assert.Same(fault.Primary, primary);
                    Assert.Same(fault.Cleanup, cleanup);
                    Assert.Same(primary, failure);
                    Assert.Same(fault.Cleanup, Assert.Single(boundary.CleanupFailures));
                    Assert.Equal(0L, rowsAfterRejectedDrop);

                    break;
                default:
                    Assert.Null(primary);
                    Assert.Null(cleanup);
                    Assert.Equal(0, createCount);
                    Assert.Equal(1, insertCount);
                    Assert.Equal(0, dropCount);

                    break;
            }
        }
    }

    /// <summary>Shares the original-count receipt with existing read-session workspace creation and cleanup.</summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ExecuteWorkspaceAsync_QueryWorkspaceLease_UsesNativeCountsWithoutAMutationFrame(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var name = "QueryWorkspaceReceipt_"
            + Guid
                .NewGuid()
                .ToString("N");

        var fault = new WorkspaceFault(name, "forge-result", operation);
        await using var context = database.CreateContext(interceptor: fault);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var binding = GraphBinding.Create(context, typeof(NativeDirectedGraph));
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 64 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        List<int> completions = [];
        fault.Armed = true;

        // Act
        var created = await MySqlGraphCommand.ExecuteWorkspaceAsync(
            session.ReadScope.Lease,
            execution,
            CreateSql(name),
            null,
            completions.Add,
            cancellationToken);

        var dropped = await MySqlGraphCommand.ExecuteCleanupAsync(
            session.ReadScope.Lease,
            DropSql(name),
            null,
            cancellationToken);

        var remaining = await CountAsync(context, name, cancellationToken);
        var mutationBoundary = session.ReadScope.Lease.MutationBoundary;

        // WHY: The Act phase deliberately closes session before Assert.Equal(0, created); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await session.DisposeAsync();

        // Assert
        Assert.Equal(0, created);
        Assert.Equal(0, dropped);
        Assert.Equal(s_expectedInt0, completions);
        Assert.Null(remaining);
        Assert.Null(mutationBoundary);
        Assert.Equal(2, fault.NativeExecutions);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
