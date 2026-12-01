namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationScopeTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompleteAsync_Failed_ReleaseKeepsTheExactPrimaryAndCanStillRestoreTheKnownMarker(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var faults = new MarkerFaults();
        await using var context = database.CreateContext(interceptor: faults);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);
        await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);
        faults.FailRelease = true;

        // Act
        var primary = await Record.ExceptionAsync(async () => await scope.CompleteAsync(cancellationToken));
        await scope.CompensateAsync(primary!, cancellationToken);

        // WHY: The Act phase deliberately closes scope before var restored = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var restored = await ReadRelationAsync(context, cancellationToken);

        // Assert
        Assert.Same(faults.ReleaseFailure, primary);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.False(facts.CompletionValidated);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.MarkerReleased);
        Assert.True(facts.FinalTransactionActive);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal((11L, 1L, 1L), restored);
        Assert.True(facts.GatesReleased);
        Assert.Null(GraphFailures.Inspect(primary!));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompleteAsync_Completion_RejectsATrackedDatabaseSwitchBeforeReleasingItsMarker(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var other = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var native = (MySqlConnection)context.Database.GetDbConnection();
        var nativeTransaction = host.GetDbTransaction();
        var thread = native.ServerThread;
        var previousTracking = await ScalarAsync(context, "SELECT @@SESSION.session_track_schema", cancellationToken);
        Assert.Equal(1L, previousTracking);
        await context.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await SetSchemaTrackingAsync(context, true, cancellationToken);
            Assert.Equal(1L, await ScalarAsync(context, "SELECT @@SESSION.session_track_schema", cancellationToken));
            Assert.Equal(database.Name, native.Database);
            var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
            var facts = new MySqlGraphMutationBoundary();
            await using var scope = await MySqlGraphMutationScope.OpenAsync(
                context
                    .Graph<NativeDirectedGraph>()
                    .InGraph(7)
                    .Binding,
                execution,
                facts,
                cancellationToken);

            await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);

            await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);
            await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertDerived, null, cancellationToken);
            await UseDatabaseAsync(context, other.Name, cancellationToken);

            // WHY: Schema tracking makes raw USE visible to the pinned native connection before
            // Graph reaches its final database query; this setup must exercise that earlier guard.
            Assert.Equal(other.Name, native.Database);
            Assert.Equal(
                other.Name,
                await GraphTemporaryWorksetTests.ScalarAsync(context, "SELECT DATABASE()", cancellationToken));

            Assert.Same(native, scope.Lease.NativeConnection);
            Assert.Same(nativeTransaction, host.GetDbTransaction());
            Assert.Same(host, context.Database.CurrentTransaction);
            Assert.Equal(thread, native.ServerThread);

            // Act
            var primary = await Record.ExceptionAsync(async () => await scope.CompleteAsync(cancellationToken));
            await scope.CompensateAsync(primary!, cancellationToken);
            var recordedCleanup = facts.CleanupFailures.ToArray();

            // WHY: The Act phase deliberately closes scope before var finalDatabase = await
            // GraphTemporaryWorksetTests.ScalarAsync( and the subsequent native-state/cleanup assertions; the using
            // declaration remains a failure-path owner if the Act phase throws.
            // ReSharper disable once DisposeOnUsingVariable
            await scope.DisposeAsync();
            var finalDatabase = await GraphTemporaryWorksetTests.ScalarAsync(
                context,
                "SELECT DATABASE()",
                cancellationToken);

            var retainedHost = context.Database.CurrentTransaction;
            var retainedThread = native.ServerThread;

            // WHY: Observe original and derived effects in their actual database without repairing
            // the recorded boundary facts; only the explicit Host abort may remove retained effects.
            await UseDatabaseAsync(context, database.Name, cancellationToken);
            var remaining = await ReadRelationAsync(context, cancellationToken);
            await host.RollbackAsync(cancellationToken);

            // WHY: Ending host precedes the next host-wrapper/context/visibility action (await using var observer =
            // database.CreateContext();); this native identity transition is part of the assertion, while using
            // remains exception-safe fallback.
            // ReSharper disable once DisposeOnUsingVariable
            await host.DisposeAsync();
            await using var observer = database.CreateContext();
            var aborted = await ReadRelationAsync(observer, cancellationToken);

            // Assert
            Assert.Equal(
                GraphQueryFailureReason.SessionChanged,
                Assert.IsType<GraphQueryException>(primary)
                    .Reason);

            Assert.Same(primary, facts.PrimaryFailure);
            Assert.Equal(other.Name, finalDatabase);
            Assert.Same(host, retainedHost);
            Assert.Equal(thread, retainedThread);
            Assert.True(facts.MarkerCreated);
            Assert.False(facts.MarkerReleased);
            Assert.False(facts.MarkerRolledBack);
            Assert.False(facts.CompletionValidated);
            Assert.Null(facts.FinalTransactionActive);
            Assert.False(facts.FinalIdentityVerified);
            Assert.Equal(4, recordedCleanup.Length);
            Assert.Equal(4, facts.CleanupFailures.Count);
            Assert.Same(recordedCleanup[0], facts.CleanupFailures[0]);
            Assert.Same(recordedCleanup[1], facts.CleanupFailures[1]);
            Assert.Same(recordedCleanup[2], facts.CleanupFailures[2]);
            Assert.Same(recordedCleanup[3], facts.CleanupFailures[3]);
            Assert.All(
                facts.CleanupFailures,
                error =>
                {
                    Assert.Equal(
                        GraphQueryFailureReason.SessionChanged,
                        Assert.IsType<GraphQueryException>(error)
                            .Reason);

                    Assert.NotSame(primary, error);
                });

            Assert.NotSame(recordedCleanup[0], recordedCleanup[1]);
            Assert.NotSame(recordedCleanup[0], recordedCleanup[2]);
            Assert.NotSame(recordedCleanup[1], recordedCleanup[2]);
            Assert.NotSame(recordedCleanup[0], recordedCleanup[3]);
            Assert.NotSame(recordedCleanup[1], recordedCleanup[3]);
            Assert.NotSame(recordedCleanup[2], recordedCleanup[3]);
            Assert.True(facts.CloseCompleted);
            Assert.True(facts.GatesReleased);
            Assert.Equal((11L, 2L, 2L), remaining);
            Assert.Equal((1L, 1L, 1L), aborted);
            Assert.Null(GraphFailures.Inspect(primary));
            Assert.Equal(0, database.Probe.OpenReaders);
        }
        finally
        {
            await RestoreSchemaTrackingRouteAsync(context, database.Name, previousTracking);
        }
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompleteAsync_Completion_RejectsAnUntrackedDatabaseSwitchAfterItsMarkerWasReleased(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var other = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var native = (MySqlConnection)context.Database.GetDbConnection();
        var nativeTransaction = host.GetDbTransaction();
        var thread = native.ServerThread;
        var previousTracking = await ScalarAsync(context, "SELECT @@SESSION.session_track_schema", cancellationToken);
        await context.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await SetSchemaTrackingAsync(context, false, cancellationToken);
            Assert.Equal(0L, await ScalarAsync(context, "SELECT @@SESSION.session_track_schema", cancellationToken));
            Assert.Equal(database.Name, native.Database);
            var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
            var facts = new MySqlGraphMutationBoundary();
            await using var scope = await MySqlGraphMutationScope.OpenAsync(
                context
                    .Graph<NativeDirectedGraph>()
                    .InGraph(7)
                    .Binding,
                execution,
                facts,
                cancellationToken);

            await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);

            await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);
            await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertDerived, null, cancellationToken);
            await UseDatabaseAsync(context, other.Name, cancellationToken);

            // WHY: Disabling this session notification keeps the real client/server routes different.
            // Prove that prerequisite before Graph runs so this case cannot silently test the early guard.
            Assert.Equal(database.Name, native.Database);
            Assert.Equal(
                other.Name,
                await GraphTemporaryWorksetTests.ScalarAsync(context, "SELECT DATABASE()", cancellationToken));

            Assert.Same(native, scope.Lease.NativeConnection);
            Assert.Same(nativeTransaction, host.GetDbTransaction());
            Assert.Same(host, context.Database.CurrentTransaction);
            Assert.Equal(thread, native.ServerThread);

            // Act
            var primary = await Record.ExceptionAsync(async () => await scope.CompleteAsync(cancellationToken));
            await scope.CompensateAsync(primary!, cancellationToken);
            var recordedCleanup = facts.CleanupFailures.ToArray();

            // WHY: The Act phase deliberately closes scope before var finalDatabase = await
            // GraphTemporaryWorksetTests.ScalarAsync( and the subsequent native-state/cleanup assertions; the using
            // declaration remains a failure-path owner if the Act phase throws.
            // ReSharper disable once DisposeOnUsingVariable
            await scope.DisposeAsync();
            var finalDatabase = await GraphTemporaryWorksetTests.ScalarAsync(
                context,
                "SELECT DATABASE()",
                cancellationToken);

            var retainedHost = context.Database.CurrentTransaction;
            var retainedThread = native.ServerThread;

            // WHY: Observe original and derived effects in their actual database without repairing
            // the recorded boundary facts; only the explicit Host abort may remove retained effects.
            await UseDatabaseAsync(context, database.Name, cancellationToken);
            var remaining = await ReadRelationAsync(context, cancellationToken);
            await host.RollbackAsync(cancellationToken);

            // WHY: Ending host precedes the next host-wrapper/context/visibility action (await using var observer =
            // database.CreateContext();); this native identity transition is part of the assertion, while using
            // remains exception-safe fallback.
            // ReSharper disable once DisposeOnUsingVariable
            await host.DisposeAsync();
            await using var observer = database.CreateContext();
            var aborted = await ReadRelationAsync(observer, cancellationToken);

            // Assert
            Assert.IsType<InvalidOperationException>(primary);
            Assert.Same(primary, facts.PrimaryFailure);
            Assert.Equal(other.Name, finalDatabase);
            Assert.Same(host, retainedHost);
            Assert.Equal(thread, retainedThread);
            Assert.True(facts.MarkerCreated);
            Assert.True(facts.MarkerReleased);
            Assert.False(facts.MarkerRolledBack);
            Assert.False(facts.CompletionValidated);
            Assert.True(facts.FinalTransactionActive);
            Assert.False(facts.FinalIdentityVerified);
            var cleanup = Assert.IsType<InvalidOperationException>(Assert.Single(facts.CleanupFailures));
            Assert.Same(Assert.Single(recordedCleanup), cleanup);
            Assert.NotSame(primary, cleanup);
            Assert.True(facts.CloseCompleted);
            Assert.True(facts.GatesReleased);
            Assert.Equal((11L, 2L, 2L), remaining);
            Assert.Equal((1L, 1L, 1L), aborted);
            Assert.Null(GraphFailures.Inspect(primary));
            Assert.Equal(0, database.Probe.OpenReaders);
        }
        finally
        {
            await RestoreSchemaTrackingRouteAsync(context, database.Name, previousTracking);
        }
    }

    [Theory]
    [MemberData(nameof(Interruptions))]
    public async Task CompleteAsync_InterruptionAfterSuccessfulMarker_ReleaseLeavesEffectsForAnExplicitHostAbort(
        string target,
        bool cancel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var clock = new MutationClock();
        var interruption = new AfterMarkerRelease(
            cancel
                ? operation.Cancel
                : clock.Expire);

        await using var context = database.CreateContext(interceptor: interruption);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxElapsedTime = TimeSpan.FromTicks(1) },
            clock,
            observations: null,
            cancellationToken: operation.Token);

        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);

        await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);
        await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertDerived, null, cancellationToken);

        // Act
        var primary = await Record.ExceptionAsync(async () => await scope.CompleteAsync(cancellationToken));
        await scope.CompensateAsync(primary!, cancellationToken);

        // WHY: The Act phase deliberately closes scope before var remaining = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var remaining = await ReadRelationAsync(context, cancellationToken);
        await host.RollbackAsync(cancellationToken);

        // WHY: Ending host precedes the next host-wrapper/context/visibility action (await using var observer =
        // database.CreateContext();); this native identity transition is part of the assertion, while using remains
        // exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await host.DisposeAsync();
        await using var observer = database.CreateContext();
        var aborted = await ReadRelationAsync(observer, cancellationToken);

        // Assert
        Assert.True(interruption.Triggered);

        if (cancel)
        {
            var canceled = Assert.IsType<OperationCanceledException>(primary, exactMatch: false);
            Assert.Equal(operation.Token, canceled.CancellationToken);
        }
        else
        {
            var budget = Assert.IsType<GraphBudgetExceededException>(primary);
            Assert.True(execution.IsOwnedBudgetFailure(budget));
            Assert.Equal(GraphBudgetKind.ElapsedTime, budget.Budget);
        }

        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(facts.MarkerCreated);
        Assert.True(facts.MarkerReleased);
        Assert.False(facts.MarkerRolledBack);
        Assert.False(facts.CompletionValidated);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal((11L, 2L, 2L), remaining);
        Assert.Equal((1L, 1L, 1L), aborted);
        Assert.Null(GraphFailures.Inspect(primary));
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
