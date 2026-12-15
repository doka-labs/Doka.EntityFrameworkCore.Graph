namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationScopeTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompensateAsync_AMissingMarker_PreservesActual1305CleanupAndDoesNotClaimLocalRollback(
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
        await host.ReleaseSavepointAsync(scope.MarkerName, cancellationToken);
        var primary = new InvalidOperationException("The outer source failed after its marker was lost.");

        // Act
        await scope.CompensateAsync(primary, cancellationToken);

        // WHY: The Act phase deliberately closes scope before var remaining = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var remaining = await ReadRelationAsync(context, cancellationToken);
        await host.RollbackAsync(cancellationToken);
        await using var observer = database.CreateContext();
        var aborted = await ReadRelationAsync(observer, cancellationToken);

        // Assert
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.False(facts.MarkerRolledBack);
        Assert.False(facts.MarkerReleased);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Collection(
            facts.CleanupFailures,
            error => Assert.Equal(
                1305,
                Assert.IsType<MySqlException>(error)
                    .Number),
            error => Assert.Equal(
                1305,
                Assert.IsType<MySqlException>(error)
                    .Number));

        Assert.Equal((11L, 2L, 1L), remaining);
        Assert.Equal((1L, 1L, 1L), aborted);
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.Null(GraphFailures.Inspect(primary));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompensateAsync_ATransactionWithoutSavepoint_SupportRetainsTheTruthfulHostAbortRequirement(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var builder = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureOptions(
            builder,
            false,
            true,
            configureServices: static services
                => services.Replace(ServiceDescriptor.Scoped<IRelationalTransactionFactory, NoSavepointFactory>()));

        await using var context = new NativeContext(builder.Options) { EngineVersion = database.Target.ServerVersion };
        database.TrackContext(context);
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
        var primary = new InvalidOperationException("The native source failed without a local rollback marker.");

        // Act
        await scope.CompensateAsync(primary, cancellationToken);

        // WHY: The Act phase deliberately closes scope before var remaining = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var remaining = await ReadRelationAsync(context, cancellationToken);
        await host.RollbackAsync(cancellationToken);
        await using var observer = database.CreateContext();
        var aborted = await ReadRelationAsync(observer, cancellationToken);

        // Assert
        Assert.False(host.SupportsSavepoints);
        Assert.False(facts.SupportsSavepoints);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.MarkerRolledBack);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.FinalIdentityVerified);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal((11L, 2L, 1L), remaining);
        Assert.Equal((1L, 1L, 1L), aborted);
        Assert.True(facts.GatesReleased);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompensateAsync_Compensation_UsesTheCurrentCompatibleWrapperOfTheOriginalNativeTransaction(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var connection = (MySqlConnection)context.Database.GetDbConnection();
        await using var native = await connection.BeginTransactionAsync(cancellationToken);
        await using var original = await context.Database.UseTransactionAsync(native, cancellationToken);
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

        // WHY: Ending original precedes the next host-wrapper/context/visibility action (await using var replacement
        // = await context.Database.UseTransactionAsync(native, cancellationToken);); this native identity transition
        // is part of the assertion, while using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await original!.DisposeAsync();
        await using var replacement = await context.Database.UseTransactionAsync(native, cancellationToken);
        var primary = new InvalidOperationException("The logical unit failed after a compatible wrapper change.");

        // Act
        await scope.CompensateAsync(primary, cancellationToken);

        // WHY: The Act phase deliberately closes scope before var restored = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var restored = await ReadRelationAsync(context, cancellationToken);

        // Assert
        Assert.NotSame(original, replacement);
        Assert.Same(native, replacement!.GetDbTransaction());
        Assert.Same(replacement, context.Database.CurrentTransaction);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.FinalTransactionActive);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal((11L, 1L, 1L), restored);
        Assert.True(facts.GatesReleased);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompensateAsync_ReplacingTheNativeTransaction_NeverCompensatesOrClosesTheNewHostUnit(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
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
        await host.RollbackAsync(cancellationToken);

        // WHY: Ending host precedes the next host-wrapper/context/visibility action (await using var replacement =
        // await context.Database.BeginTransactionAsync(cancellationToken);); this native identity transition is part
        // of the assertion, while using remains exception-safe fallback.
        // ReSharper disable once DisposeOnUsingVariable
        await host.DisposeAsync();
        await using var replacement = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var primary = new InvalidOperationException("The host replaced the native epoch.");

        // Act
        await scope.CompensateAsync(primary, cancellationToken);

        // WHY: The Act phase deliberately closes scope before var own = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var own = await ReadRelationAsync(context, cancellationToken);
        var activity = await MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken);

        // Assert
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.Same(replacement, context.Database.CurrentTransaction);
        Assert.False(facts.MarkerRolledBack);
        Assert.False(facts.FinalIdentityVerified);
        Assert.Null(facts.FinalTransactionActive);
        Assert.Equal(4, facts.CleanupFailures.Count);
        Assert.Equal(
            4,
            facts
                .CleanupFailures
                .Distinct(ReferenceEqualityComparer.Instance)
                .Count());

        Assert.All(
            facts.CleanupFailures,
            error => Assert.Equal(
                GraphQueryFailureReason.SessionChanged,
                Assert.IsType<GraphQueryException>(error)
                    .Reason));

        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.True(activity);
        Assert.Equal((11L, 1L, 1L), own);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompensateAsync_Compensation_KeepsItsPrimaryWhenATrackedDatabaseSwitchBlocksAllThreeGuards(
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
            var primary = new InvalidOperationException("The source failed before its final route changed.");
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
            Assert.False(facts.MarkerReleased);
            Assert.False(facts.MarkerRolledBack);
            Assert.False(facts.CompletionValidated);
            Assert.Null(facts.FinalTransactionActive);
            Assert.False(facts.FinalIdentityVerified);
            AssertDistinctSessionCleanupFailures(recordedCleanup, facts.CleanupFailures, primary);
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

    private static void AssertDistinctSessionCleanupFailures(
        Exception[] recordedCleanup,
        IReadOnlyList<Exception> cleanupFailures,
        Exception? primary
    )
    {
        Assert.Equal(4, recordedCleanup.Length);
        Assert.Equal(4, cleanupFailures.Count);
        Assert.Same(recordedCleanup[0], cleanupFailures[0]);
        Assert.Same(recordedCleanup[1], cleanupFailures[1]);
        Assert.Same(recordedCleanup[2], cleanupFailures[2]);
        Assert.Same(recordedCleanup[3], cleanupFailures[3]);
        Assert.All(
            cleanupFailures,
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
    }
}
