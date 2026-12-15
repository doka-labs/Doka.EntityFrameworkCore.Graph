namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationScopeTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task
        CompensateAsync_Compensation_KeepsItsPrimaryWhenUntrackedFinalDatabaseIdentityFailsAfterLocalRollback(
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
            var primary = new InvalidOperationException("The source failed before its final route changed.");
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
            await scope.CompensateAsync(primary, cancellationToken);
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
            Assert.Same(primary, facts.PrimaryFailure);
            Assert.Equal(other.Name, finalDatabase);
            Assert.Same(host, retainedHost);
            Assert.Equal(thread, retainedThread);
            Assert.True(facts.MarkerCreated);
            Assert.True(facts.MarkerReleased);
            Assert.True(facts.MarkerRolledBack);
            Assert.False(facts.CompletionValidated);
            Assert.True(facts.FinalTransactionActive);
            Assert.False(facts.FinalIdentityVerified);
            var cleanup = Assert.IsType<InvalidOperationException>(Assert.Single(facts.CleanupFailures));
            Assert.Same(Assert.Single(recordedCleanup), cleanup);
            Assert.NotSame(primary, cleanup);
            Assert.True(facts.CloseCompleted);
            Assert.True(facts.GatesReleased);
            Assert.Equal((11L, 1L, 1L), remaining);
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
    public async Task CompensateAsync_IndependentCleanupFailures_KeepTheirOriginalObjectsAndOrderAfterThePrimary(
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
        var primary = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            "INSERT INTO `MutationDerived` (`Id`,`Value`) VALUES (1,999)",
            null,
            cancellationToken));

        faults.FailRollback = true;
        faults.FailRelease = true;

        // Act
        await scope.CompensateAsync(primary!, cancellationToken);

        // WHY: The Act phase deliberately closes scope before var remaining = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var remaining = await ReadRelationAsync(context, cancellationToken);

        // Assert
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(primary)
                .Number);

        Assert.Same(primary, facts.PrimaryFailure);
        Assert.Collection(
            facts.CleanupFailures,
            error => Assert.Same(faults.RollbackFailure, error),
            error => Assert.Same(faults.ReleaseFailure, error));

        Assert.False(facts.MarkerRolledBack);
        Assert.False(facts.MarkerReleased);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.Equal((11L, 2L, 1L), remaining);
        Assert.Null(GraphFailures.Inspect(primary));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompensateAsync_ACanceledCleanupToken_CannotBeMistakenForSuccessfulLocalRestoration(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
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
        using var cleanup = new CancellationTokenSource();
        await cleanup.CancelAsync();
        var primary = new InvalidOperationException("The unit failed before its cleanup was canceled.");

        // Act
        await scope.CompensateAsync(primary, cleanup.Token);

        // WHY: The Act phase deliberately closes scope before var remaining = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var remaining = await ReadRelationAsync(context, cancellationToken);

        // Assert
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.False(facts.MarkerRolledBack);
        Assert.False(facts.MarkerReleased);
        Assert.Null(facts.FinalTransactionActive);
        Assert.False(facts.FinalIdentityVerified);
        Assert.Equal(3, facts.CleanupFailures.Count);
        Assert.All(facts.CleanupFailures, error => Assert.IsType<OperationCanceledException>(error, exactMatch: false));
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.Equal((11L, 2L, 1L), remaining);
    }
}
