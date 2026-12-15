namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeFaultOriginTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Preserves an actual original pending Task and excludes nested Host cleanup from forward evidence.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BeginCommandExecution_PendingErrorTaskAndNestedOldError_KeepTheOriginalForwardEvidence(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var oldFailure = await OldAbortAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            boundary,
            cancellationToken);

        var original = new PendingErrorOriginal(Original(context));
        var diagnostics = new MySqlGraphCommandDiagnostics(original, scope.Lease, null, boundary);
        var builder = context
            .GetService<IRelationalCommandBuilderFactory>()
            .Create();

        var command = builder
            .Append(DuplicateSql)
            .Build();

        var parameters = new RelationalCommandParameterObject(
            scope.Lease.Connection,
            null,
            null,
            context,
            diagnostics,
            CommandSource.Unknown);

        await using var nested = scope.Lease.NativeConnection.CreateCommand();
        nested.Transaction = host.GetDbTransaction() as MySqlTransaction
            ?? throw new InvalidOperationException("The actual native transaction is absent.");

        // Act
        Exception? failure;
        Task returned;
        MySqlGraphNativeCommandFailure? captured;

        using (scope.Lease.BeginCommandExecution())
        {
            // WHY: The race and later result await require one shared Task, not two ValueTask consumers.
            var pending = Record
                .ExceptionAsync(() => command.ExecuteNonQueryAsync(parameters, cancellationToken))
                .AsTask();

            await Task
                .WhenAny(pending, original.Entered.Task)
                .WaitAsync(cancellationToken);

            captured = boundary.NativeCommandFailure;
            original.LogExecution = false;
            _ = diagnostics.ShouldLogCommandExecute(DateTimeOffset.UtcNow);
            returned = diagnostics.CommandErrorAsync(
                scope.Lease.Connection,
                nested,
                "nested Host cleanup",
                context,
                DbCommandMethod.ExecuteNonQuery,
                Guid.NewGuid(),
                scope.Lease.Connection.ConnectionId,
                oldFailure,
                DateTimeOffset.UtcNow,
                TimeSpan.Zero,
                CommandSource.Unknown,
                cancellationToken);

            original.Release.TrySetResult();
            failure = await pending;
        }

        var primary = failure ?? throw new InvalidOperationException("The duplicate command unexpectedly succeeded.");
        await scope.CompensateAsync(primary, CancellationToken.None);

        // WHY: The Act phase deliberately closes scope before Assert.Same(original.Release.Task, returned); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();

        // Assert
        Assert.Same(original.Release.Task, returned);
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(primary)
                .Number);

        Assert.Same(
            primary,
            Assert.IsType<MySqlGraphNativeCommandFailure>(captured)
                .Exception);

        Assert.Same(captured, boundary.NativeCommandFailure);
        Assert.Equal(1, original.NativeErrors);
        Assert.Equal(2, original.ErrorCalls);
        Assert.True(boundary.FinalTransactionActive);
        Assert.True(boundary.GatesReleased);
    }

    /// <summary>Never uses a selected logger's false decision to qualify a deliberately foreign logger route.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BeginCommandExecution_ForeignLoggerWithoutAnAlias_CannotConsumeAnotherLoggersFalseDecision(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var oldFailure = await OldAbortAsync(database, cancellationToken);
        await using var context = CreateContext(database, noEvents: true);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await context.Database.ExecuteSqlRawAsync("DO 1", cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            boundary,
            cancellationToken);

        var callback = new CallbackFailure("async-executing", oldFailure) { Armed = true };
        await using var foreign = database.CreateContext(interceptor: callback);
        var foreignLogger = foreign.GetService<IRelationalCommandDiagnosticsLogger>();
        var builder = context
            .GetService<IRelationalCommandBuilderFactory>()
            .Create();

        var command = builder
            .Append(TargetSql)
            .Build();

        var parameters = new RelationalCommandParameterObject(
            scope.Lease.Connection,
            null,
            null,
            foreign,
            foreignLogger,
            CommandSource.Unknown);

        // Act
        Exception? failure;
        bool decision;

        using (scope.Lease.BeginCommandExecution())
        {
            decision = scope.Lease.CommandDiagnostics.ShouldLogCommandExecute(DateTimeOffset.UtcNow);
            failure = await Record.ExceptionAsync(() => command.ExecuteNonQueryAsync(parameters, cancellationToken));
        }

        var primary = failure ?? throw new InvalidOperationException("The foreign Host callback did not fail.");
        await scope.CompensateAsync(primary, CancellationToken.None);

        // WHY: The Act phase deliberately closes scope before Assert.False(decision); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();

        // Assert
        Assert.False(decision);
        Assert.Same(oldFailure, primary);
        Assert.True(callback.Triggered);
        Assert.Null(boundary.NativeCommandFailure);
        Assert.True(boundary.FinalTransactionActive);
        Assert.True(boundary.GatesReleased);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Allows actual command reuse only after a complete successful callback, including default command ids.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task BeginCommandExecution_SuccessfulCallbackCompletion_AllowsAReusedCommandsNoEventFault(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            boundary,
            cancellationToken);

        await ProtectAsync(scope, cancellationToken);
        var original = new DecisionsOriginal(Original(context));
        var diagnostics = new MySqlGraphCommandDiagnostics(original, scope.Lease, null, boundary);
        await using var command = scope.Lease.NativeConnection.CreateCommand();
        command.Transaction = host.GetDbTransaction() as MySqlTransaction
            ?? throw new InvalidOperationException("The actual native transaction is absent.");

        command.CommandText = TargetSql;
        var at = DateTimeOffset.UtcNow;

        // Act
        Exception? failure;
        int changed;

        using (scope.Lease.BeginCommandExecution())
        {
            _ = diagnostics.ShouldLogCommandExecute(at);

            // WHY: This probe deliberately drives synchronous diagnostics to preserve the original native fault
            // origin.
            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            _ = diagnostics.CommandNonQueryExecuting(
                scope.Lease.Connection,
                command,
                TargetSql,
                context,
                Guid.Empty,
                scope.Lease.Connection.ConnectionId,
                at,
                CommandSource.Unknown);

            // WHY: This probe deliberately executes the synchronous native producer, not its async counterpart.
            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            changed = command.ExecuteNonQuery();

            // WHY: This probe deliberately settles synchronous diagnostics for the actual synchronous native
            // producer.
            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            _ = diagnostics.CommandNonQueryExecuted(
                scope.Lease.Connection,
                command,
                TargetSql,
                context,
                Guid.Empty,
                scope.Lease.Connection.ConnectionId,
                changed,
                at,
                TimeSpan.Zero,
                CommandSource.Unknown);

            original.LogExecution = false;
            _ = diagnostics.ShouldLogCommandExecute(DateTimeOffset.UtcNow);
            command.CommandText = DuplicateSql;

            // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            failure = Record.Exception(() => command.ExecuteNonQuery());
            var observed = failure ?? throw new InvalidOperationException("The duplicate command did not fail.");

            // WHY: The original synchronous native failure must flow through the synchronous Host error callback.
            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            diagnostics.CommandError(
                scope.Lease.Connection,
                command,
                DuplicateSql,
                context,
                DbCommandMethod.ExecuteNonQuery,
                Guid.Empty,
                scope.Lease.Connection.ConnectionId,
                observed,
                DateTimeOffset.UtcNow,
                TimeSpan.Zero,
                CommandSource.Unknown);
        }

        var primary = failure ?? throw new InvalidOperationException("The duplicate command did not fail.");
        await scope.CompensateAsync(primary, CancellationToken.None);

        // WHY: The Act phase deliberately closes scope before var value = await ScalarAsync(context, "SELECT `Value`
        // FROM `OriginRows` WHERE `Id` = 1", cancellationToken); and the subsequent native-state/cleanup assertions;
        // the using declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var value = await ScalarAsync(context, "SELECT `Value` FROM `OriginRows` WHERE `Id` = 1", cancellationToken);

        // Assert
        Assert.Equal(1, changed);
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(primary)
                .Number);

        var evidence = Assert.IsType<MySqlGraphNativeCommandFailure>(boundary.NativeCommandFailure);
        Assert.Same(primary, evidence.Exception);
        Assert.Equal(Guid.Empty, evidence.CommandId);
        Assert.Equal(1, value);
        Assert.True(boundary.FinalTransactionActive);
        Assert.True(boundary.GatesReleased);
    }
}
