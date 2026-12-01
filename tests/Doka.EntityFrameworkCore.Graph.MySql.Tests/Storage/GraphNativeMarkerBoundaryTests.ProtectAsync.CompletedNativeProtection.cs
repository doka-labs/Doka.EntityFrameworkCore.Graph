namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeMarkerBoundaryTests
{
    /// <summary>Retains real empty-range locks after compensation without fixture-only engine priming.</summary>
    [Theory]
    [MemberData(nameof(Participants))]
    public async Task ProtectAsync_CompletedNativeProtection_PrecedesTheMarkerAndRetainsActualLocks(
        string target,
        bool preEnlisted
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

        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        if (preEnlisted)
        {
            _ = await ScalarAsync(context, "SELECT COUNT(*) FROM `NativeGraphs`", cancellationToken);
        }

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var openedWithMarker = facts.MarkerCreated;
        await using var writerContext = database.CreateContext();
        await using var writer = new MySqlConnection(
            writerContext.Database.GetDbConnection()
                .ConnectionString);

        await writer.OpenAsync(cancellationToken);
        await ExecuteAsync(writer, "SET SESSION innodb_lock_wait_timeout = 1", cancellationToken);
        const string insert = "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)";
        var primary = new InvalidOperationException("The protected unit failed without original effects.");

        // Act
        await ProtectAsync(scope, context, cancellationToken);
        var established = facts.HasQualifiedRollbackMarker;
        var before = await Record.ExceptionAsync(async () => await ExecuteAsync(writer, insert, cancellationToken));
        await scope.CompensateAsync(primary, cancellationToken);
        var after = await Record.ExceptionAsync(async () => await ExecuteAsync(writer, insert, cancellationToken));

        // WHY: The Act phase deliberately closes scope before await host.CommitAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.CommitAsync(cancellationToken);
        int? inserted = null;
        var final = await Record.ExceptionAsync(async () =>
        {
            inserted = await ExecuteAsync(writer, insert, cancellationToken);
        });

        // Assert
        Assert.False(openedWithMarker);
        Assert.True(established);
        Assert.True(facts.ProtectionEstablished);
        Assert.True(facts.MarkerCreationAttempted);
        Assert.True(facts.MarkerCreated);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.MarkerReleased);
        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(before)
                .Number);

        Assert.Equal(
            1205,
            Assert.IsType<MySqlException>(after)
                .Number);

        Assert.Null(final);
        Assert.Equal(1, inserted);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Preserves final Host callbacks and rejects suppressed, failed or unfinished native evidence.</summary>
    [Theory]
    [MemberData(nameof(Failures))]
    public async Task ProtectAsync_FailedReadOrFinalHostMarkerCallbacks_CannotAdmitEffects(
        string target,
        string mode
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

        using var fake = new DataTable();
        fake.Columns.Add("Value", typeof(int));
        var primary = new IOException("The actual reader or Host marker callback failed.");
        var faults = new Faults(mode, primary, fake);
        await using var context = database.CreateContext(interceptor: faults);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => ProtectAsync(scope, context, cancellationToken));
        var effect = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)",
            null,
            cancellationToken));

        await scope.CompensateAsync(
            error ?? throw new InvalidOperationException("The failed proof was admitted."),
            cancellationToken);

        // WHY: The Act phase deliberately closes scope before var beforeAbort = await ScalarAsync( and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var beforeAbort = await ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeGraphs` WHERE `Id` = 702",
            cancellationToken);

        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.NotNull(error);
        Assert.NotNull(effect);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.HasQualifiedRollbackMarker);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Equal(0L, beforeAbort);
        Assert.Equal(
            mode is "suppress-create" or "throw-creating" or "throw-created",
            facts.MarkerCreationAttempted);

        if (mode is "throw-read" or "dispose-read" or "throw-creating" or "throw-created")
        {
            Assert.Same(primary, error);
        }
        else
        {
            Assert.IsType<GraphMutationRejectedException>(error);
        }

        Assert.Equal(
            mode is "suppress-create" or "throw-creating" or "throw-created"
                ? 1
                : 0,
            faults.CreatingCalls);

        Assert.Equal(
            mode is "suppress-create" or "throw-created"
                ? 1
                : 0,
            faults.CreatedCalls);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Accepts a genuine decorated native reader by observing closure of its original driver reader.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ProtectAsync_RealNativeReaderWrappingAndLaterTransactionInterceptors_PreserveTheBoundary(
        string target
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

        using var fake = new DataTable();
        var faults = new Faults("wrap-read", new IOException("Unused failure."), fake);
        await using var context = database.CreateContext(interceptor: faults);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        await ProtectAsync(scope, context, cancellationToken);
        var inserted = await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)",
            null,
            cancellationToken);

        await scope.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes scope before var rows = await ScalarAsync( and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var rows = await ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `NativeGraphs` WHERE `Id` = 702",
            cancellationToken);

        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(1, inserted);
        Assert.Equal(1L, rows);
        Assert.True(facts.HasQualifiedRollbackMarker);
        Assert.True(facts.MarkerReleased);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(1, faults.CreatingCalls);
        Assert.Equal(1, faults.CreatedCalls);
        Assert.Equal(1, faults.WrappedReaders);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects cleanup and effects while an actual Host marker callback remains suspended.</summary>
    [Theory]
    [MemberData(nameof(Suspensions))]
    public async Task ProtectAsync_SuspendedMarkerCallbacks_KeepTheScopeSerializedUntilTheRealAwaitCompletes(
        string target,
        bool afterCreated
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

        var suspended = new Suspended(afterCreated);
        await using var context = database.CreateContext(interceptor: suspended);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            facts,
            cancellationToken);

        // Act
        var pending = Record

            // WHY: This probe races disposal against a pending read and joins every actor before final resource
            // teardown.
            // ReSharper disable once AccessToDisposedClosure
            .ExceptionAsync(() => ProtectAsync(

                // WHY: The pending protection task is awaited before this scope is disposed.
                // ReSharper disable once AccessToDisposedClosure
                scope,

                // WHY: The pending protection task is released and awaited before the context is disposed.
                // ReSharper disable once AccessToDisposedClosure
                context,
                cancellationToken))
            .AsTask();

        await suspended.Entered.Task.WaitAsync(cancellationToken);
        var beforeRelease = pending.IsCompleted;
        var disposal = Record

            // WHY: This probe races disposal against a pending read and joins every actor before final resource
            // teardown.
            // WHY: Scope is explicitly released at the selected test transition and again on the final
            // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
            // ReSharper disable once AccessToDisposedClosure
            // ReSharper disable once DisposeOnUsingVariable
            .ExceptionAsync(async () => await scope.DisposeAsync())
            .AsTask();

        var effect = Record
            .ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(

                // WHY: This probe races disposal against a pending read and joins every actor before final resource
                // teardown.
                // ReSharper disable once AccessToDisposedClosure
                scope.Lease,
                execution,
                "INSERT INTO `NativeGraphs` (`Id`) VALUES (702)",
                null,
                cancellationToken))
            .AsTask();

        var disposalCompleted = disposal.IsCompleted;
        var effectCompleted = effect.IsCompleted;
        suspended.Release.TrySetResult(true);
        var markerFailure = await pending;
        var disposalFailure = await disposal;
        var effectFailure = await effect;
        await scope.CompleteAsync(cancellationToken);

        // WHY: Scope is explicitly released at the selected test transition and again on the final
        // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using owner.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.False(beforeRelease);
        Assert.True(disposalCompleted);
        Assert.True(effectCompleted);
        Assert.IsType<InvalidOperationException>(disposalFailure);
        Assert.IsType<InvalidOperationException>(effectFailure);
        Assert.Null(markerFailure);
        Assert.True(facts.HasQualifiedRollbackMarker);
        Assert.True(facts.MarkerReleased);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
