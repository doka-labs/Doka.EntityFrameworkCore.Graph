namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies actual ADO origin separately from Host callback failures and whole-Host abort proof.</summary>
public sealed class GraphNativeFaultOriginTests
{
    private const string TargetSql = "UPDATE `OriginRows` SET `Value` = `Value` + 1 WHERE `Id` = 1";
    private const string DuplicateSql = "INSERT INTO `OriginDuplicates` (`Id`,`Value`) VALUES (1,99)";
    private const string SuppressedSql = "THIS IS DELIBERATELY NOT NATIVE SQL";
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">The existing owner of isolated native databases and pinned server profiles.</param>
    public GraphNativeFaultOriginTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets actual Graph/EF scalar producers and the default/explicit no-event logger profiles.</summary>
    public static TheoryData<string, bool, bool> NativeProfiles
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false, false);
                cases.Add(targets[index].Alias, false, true);
                cases.Add(targets[index].Alias, true, false);
                cases.Add(targets[index].Alias, true, true);
            }

            return cases;
        }
    }

    /// <summary>Gets independent creation, synchronous, asynchronous and suspended callback failures.</summary>
    public static TheoryData<string, string> CallbackProfiles
    {
        get
        {
            var cases = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();
            string[] profiles =
            [
                "creating", "created", "initialized", "sync-executing", "sync-executed",
                "async-executing", "async-executed", "pending-executing", "pending-executed",
            ];

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var profile in profiles)
                {
                    cases.Add(targets[index].Alias, profile);
                }
            }

            return cases;
        }
    }

    /// <summary>Gets a driver callback with an active Host or a real tracked rollback that changes its epoch.</summary>
    public static TheoryData<string, bool> DriverProfiles
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false);
                cases.Add(targets[index].Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Gets actual creation and synchronous/asynchronous execution redirection callbacks.</summary>
    public static TheoryData<string, string> RedirectionProfiles
    {
        get
        {
            var cases = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, "initialized");
                cases.Add(targets[index].Alias, "sync-executing");
                cases.Add(targets[index].Alias, "async-executing");
            }

            return cases;
        }
    }

    /// <summary>Retains the actual later abort, rather than a handled duplicate or marker-cleanup failure.</summary>
    [Theory]
    [MemberData(nameof(NativeProfiles))]
    public async Task RecordPossibleEffect_Actual_ForwardAbortReplacesHandledFaultButCleanupDoesNotReplaceIt(
        string target,
        bool noEvents,
        bool efRows
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = CreateContext(database, noEvents);
        await OpenSnapshotAsync(context, cancellationToken);

        if (!database.Target.IsMariaDb)
        {
            await MySqlTestDeadlock.CreateRowsAsync(context, cancellationToken);
        }

        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await ExecuteAsync(context, "INSERT INTO `OriginSentinel` (`Id`,`Value`) VALUES (9,90)", cancellationToken);
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var boundary = new MySqlGraphMutationBoundary();
        await using var scope = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            boundary,
            cancellationToken);

        await ProtectAsync(scope, cancellationToken);

        var before = await ScalarAsync(context, "SELECT `Value` FROM `OriginRows` WHERE `Id` = 1", cancellationToken);
        await using var writer = database.CreateContext();
        var changed = await writer.Database.ExecuteSqlRawAsync(
            "UPDATE `OriginRows` SET `Value` = 2 WHERE `Id` = 1",
            cancellationToken);

        // Act
        boundary.RecordPossibleEffect();
        var handled = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            DuplicateSql,
            null,
            cancellationToken));

        var firstEvidence = boundary.NativeCommandFailure;

        async Task DispatchAsync(
            CancellationToken operationCancellationToken
        )
        {
            if (efRows)
            {
                // WHY: The awaited native dispatch finishes before the captured context and mutation scope are
                // disposed.
                // ReSharper disable once AccessToDisposedClosure
                var query = context
                    .Set<OriginRow>()
                    .FromSqlRaw(
                        "SELECT `Id`,`Value` FROM `OriginRows` WHERE `Id` = 1 FOR UPDATE")
                    .Select(row => row.Value);

                using var rows = await MySqlGraphRows<long>.ReadAsync(
                    query,
                    execution,
                    1,

                    // WHY: The awaited native dispatch finishes before the captured context and mutation scope are
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    lease: scope.Lease,
                    cancellationToken: operationCancellationToken);
            }
            else
            {
                await using var reader = await MySqlGraphCommand.ReadAsync(

                    // WHY: The awaited native dispatch finishes before the captured context and mutation scope are
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    scope.Lease,
                    execution,
                    "SELECT `Id`,`Value` FROM `OriginRows` WHERE `Id` = 1 FOR UPDATE",
                    null,
                    operationCancellationToken);

                await reader.DbDataReader.ReadAsync(operationCancellationToken);
            }
        }

        var failure = database.Target.IsMariaDb
            ? await Record.ExceptionAsync(() => DispatchAsync(cancellationToken))
            : await MySqlTestDeadlock.AbortHostAsync(
                context,
                writer,
                "SELECT `Id` FROM `OriginRows` WHERE `Id`=1 FOR UPDATE",
                DispatchAsync,
                cancellationToken);

        var primary = failure ?? throw new InvalidOperationException("The native stale row unexpectedly succeeded.");
        var finalEvidence = boundary.NativeCommandFailure;
        var noAuthority = scope.Lease.HostProofAuthority is null;
        var sameLease = finalEvidence?.BelongsTo(scope.Lease);
        await scope.CompensateAsync(primary, CancellationToken.None);
        var afterCleanup = boundary.NativeCommandFailure;

        // WHY: The Act phase deliberately closes scope before await using var observer = database.CreateContext();
        // and the subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if
        // the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        await using var observer = database.CreateContext();
        var sentinel = await ScalarAsync(
            observer,
            "SELECT COUNT(*) FROM `OriginSentinel` WHERE `Id` = 9",
            cancellationToken);

        var committed = await ScalarAsync(
            observer,
            "SELECT `Value` FROM `OriginRows` WHERE `Id` = 1",
            cancellationToken);

        // Assert
        Assert.Equal(1, before);
        Assert.Equal(1, changed);
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(handled)
                .Number);

        Assert.Same(
            handled,
            Assert.IsType<MySqlGraphNativeCommandFailure>(firstEvidence)
                .Exception);

        Assert.Equal(
            database.Target.IsMariaDb
                ? 1020
                : 1213,
            Assert.IsType<MySqlException>(primary)
                .Number);

        Assert.Same(
            primary,
            Assert.IsType<MySqlGraphNativeCommandFailure>(finalEvidence)
                .Exception);

        Assert.Same(finalEvidence, afterCleanup);
        Assert.True(sameLease);
        Assert.True(noAuthority);
        Assert.False(boundary.FinalTransactionActive);
        Assert.True(boundary.FinalIdentityVerified);
        Assert.Equal(2, committed);
        Assert.Equal(0, sentinel);
        Assert.Collection(
            boundary.CleanupFailures,
            cleanupFailure => Assert.Equal(
                1305,
                Assert.IsType<MySqlException>(cleanupFailure)
                    .Number),
            cleanupFailure => Assert.Equal(
                1305,
                Assert.IsType<MySqlException>(cleanupFailure)
                    .Number));

        Assert.True(boundary.GatesReleased);
        Assert.Null(GraphFailures.Inspect(primary));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Does not promote an old real native error thrown by a Host callback to ADO execution origin.</summary>
    [Theory]
    [MemberData(nameof(CallbackProfiles))]
    public async Task RecordPossibleEffect_HostCallbackOldNativeErrors_PreserveIdentityWithoutNativeOrigin(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var oldFailure = await OldAbortAsync(database, cancellationToken);
        var callback = new CallbackFailure(profile, oldFailure);
        await using var context = database.CreateContext(interceptor: callback);
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await ExecuteAsync(context, "INSERT INTO `OriginSentinel` (`Id`,`Value`) VALUES (9,90)", cancellationToken);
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
        callback.Armed = true;

        // Act
        boundary.RecordPossibleEffect();

        // WHY: WhenAny and the final await share this result. Convert xUnit's ValueTask once
        // so its single-consumption contract also holds when the callback suspends.
        var pending = Record
            .ExceptionAsync(() => ExecuteTargetAsync(

                // WHY: The started operation is released and awaited before the outer native scope is disposed.
                // ReSharper disable once AccessToDisposedClosure
                scope,
                execution,
                !profile.StartsWith("sync-", StringComparison.Ordinal),
                cancellationToken))
            .AsTask();

        MySqlGraphNativeCommandFailure? whilePending = null;

        if (profile.StartsWith("pending-", StringComparison.Ordinal))
        {
            await Task
                .WhenAny(pending, callback.Entered.Task)
                .WaitAsync(cancellationToken);

            whilePending = boundary.NativeCommandFailure;
            callback.Release.TrySetResult();
        }

        var failure = await pending;
        var primary = failure ?? throw new InvalidOperationException("The armed Host callback did not fail.");
        await scope.CompensateAsync(primary, CancellationToken.None);

        // WHY: The Act phase deliberately closes scope before var active = await
        // MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var active = await MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken);
        var restored = await ScalarAsync(context, "SELECT `Value` FROM `OriginRows` WHERE `Id` = 1", cancellationToken);
        var sentinel = await ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `OriginSentinel` WHERE `Id` = 9",
            cancellationToken);

        // Assert
        Assert.Same(oldFailure, primary);
        Assert.True(callback.Triggered);
        Assert.Null(whilePending);
        Assert.Null(boundary.NativeCommandFailure);
        Assert.True(active);
        Assert.Equal(1, restored);
        Assert.Equal(1, sentinel);
        Assert.True(boundary.MarkerRolledBack);
        Assert.True(boundary.GatesReleased);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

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

    /// <summary>Rejects actual commands redirected outside a no-N marker before their native I/O.</summary>
    [Theory]
    [MemberData(nameof(RedirectionProfiles))]
    public async Task RecordPossibleEffect_ForeignCommands_AreRejectedBeforeNativeIoWithoutAllocatingAProofAuthority(
        string target,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var foreign = database.CreateContext();
        await foreign.Database.OpenConnectionAsync(cancellationToken);
        var callback = new RedirectCommand(profile, foreign.Database.GetDbConnection());
        await using var context = database.CreateContext(interceptor: callback);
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
        callback.Armed = true;

        // Act
        boundary.RecordPossibleEffect();
        var failure = await Record.ExceptionAsync(() => ExecuteTargetAsync(
            scope,
            execution,
            profile != "sync-executing",
            cancellationToken));

        var primary = failure ?? throw new InvalidOperationException("The foreign command was not rejected.");
        var noAuthority = scope.Lease.HostProofAuthority is null;
        await scope.CompensateAsync(primary, CancellationToken.None);

        // WHY: The Act phase deliberately closes scope before var untouched = await ScalarAsync( and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var untouched = await ScalarAsync(
            foreign,
            "SELECT `Value` FROM `OriginRows` WHERE `Id` = 1",
            cancellationToken);

        callback.Armed = false;
        var unrelated = await foreign.Database.ExecuteSqlRawAsync(TargetSql, cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(primary)
                .Reason);

        Assert.True(callback.Triggered);
        Assert.True(noAuthority);
        Assert.Null(boundary.NativeCommandFailure);
        Assert.Equal(1, untouched);
        Assert.Equal(1, unrelated);
        Assert.True(boundary.MarkerRolledBack);
        Assert.True(boundary.FinalTransactionActive);
        Assert.True(boundary.GatesReleased);
        Assert.Empty(boundary.CleanupFailures);
    }

    /// <summary>Balances only the reader's extra EF reference after a no-N creation rejection.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RecordPossibleEffect_RejectedNoProofReaderCreation_RetainsOnlyTheOriginalHostOpenReference(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var foreign = database.CreateContext();
        await foreign.Database.OpenConnectionAsync(cancellationToken);
        var callback = new RedirectCommand("initialized", foreign.Database.GetDbConnection());
        await using var context = database.CreateContext(interceptor: callback);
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
        var native = scope.Lease.NativeConnection;
        var transaction = scope.Lease.NativeTransaction;
        callback.Armed = true;

        // Act
        boundary.RecordPossibleEffect();
        var failure = await Record.ExceptionAsync(async () =>
        {
            await using var unexpected = await MySqlGraphCommand.ReadAsync(
                scope.Lease,
                execution,
                TargetSql,
                null,
                cancellationToken);
        });

        var primary = failure ?? throw new InvalidOperationException("The foreign reader command was not rejected.");
        var noAuthority = scope.Lease.HostProofAuthority is null;
        await scope.CompensateAsync(primary, CancellationToken.None);

        // WHY: The Act phase deliberately closes scope before var hostStillOpen = native.State; and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var hostStillOpen = native.State;
        var sameTransaction = ReferenceEquals(transaction, context.Database.CurrentTransaction?.GetDbTransaction());
        var untouched = await ScalarAsync(
            foreign,
            "SELECT `Value` FROM `OriginRows` WHERE `Id` = 1",
            cancellationToken);

        await host.RollbackAsync(cancellationToken);
        var afterHostRollback = native.State;

        // WHY: Snapshot the actual reference lifetime first. If this regression fails, the test
        // still releases a leaked EF reference before the isolated database fixture is disposed.
        await context.Database.CloseConnectionAsync();

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(primary)
                .Reason);

        Assert.Same(primary, boundary.PrimaryFailure);
        Assert.True(callback.Triggered);
        Assert.Equal(1, callback.ReplacementDisposals);
        Assert.True(noAuthority);
        Assert.Null(boundary.NativeCommandFailure);
        Assert.Equal(1, untouched);
        Assert.Equal(ConnectionState.Open, hostStillOpen);
        Assert.True(sameTransaction);
        Assert.Equal(ConnectionState.Closed, afterHostRollback);
        Assert.True(boundary.MarkerRolledBack);
        Assert.True(boundary.FinalTransactionActive);
        Assert.True(boundary.GatesReleased);
        Assert.Empty(boundary.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Does not infer native execution from a suppressed command whose executed callback throws.</summary>
    [Theory]
    [MemberData(nameof(DriverProfiles))]
    public async Task ExecuteTargetAsync_SuppressionAndAFailingExecutedCallback_SupplyNoNativeOrigin(
        string target,
        bool asynchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var oldFailure = await OldAbortAsync(database, cancellationToken);
        var callback = new SuppressedFailure(oldFailure);
        await using var context = database.CreateContext(interceptor: callback);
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

        // Act
        var failure = await Record.ExceptionAsync(() => ExecuteTargetAsync(
            scope,
            execution,
            asynchronous,
            cancellationToken,
            SuppressedSql));

        var primary = failure ?? throw new InvalidOperationException("The suppressed callback unexpectedly succeeded.");
        await scope.CompensateAsync(primary, CancellationToken.None);

        // WHY: The Act phase deliberately closes scope before var value = await ScalarAsync(context, "SELECT `Value`
        // FROM `OriginRows` WHERE `Id` = 1", cancellationToken); and the subsequent native-state/cleanup assertions;
        // the using declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var value = await ScalarAsync(context, "SELECT `Value` FROM `OriginRows` WHERE `Id` = 1", cancellationToken);

        // Assert
        Assert.Same(oldFailure, primary);
        Assert.True(callback.Suppressed);
        Assert.True(callback.Executed);
        Assert.Null(boundary.NativeCommandFailure);
        Assert.Equal(1, value);
        Assert.True(boundary.FinalTransactionActive);
        Assert.True(boundary.GatesReleased);
    }

    /// <summary>
    /// Retains the actual driver failure before a Host Error callback replaces its outward exception.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_HostErrorReplacement_DoesNotEraseActualExecutionEvidence(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var callback = new ErrorReplacement();
        await using var context = database.CreateContext(interceptor: callback);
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

        // Act
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            DuplicateSql,
            null,
            cancellationToken));

        var primary = failure ?? throw new InvalidOperationException("The duplicate command unexpectedly succeeded.");
        await scope.CompensateAsync(primary, CancellationToken.None);

        // WHY: The Act phase deliberately closes scope before Assert.Same(callback.Replacement, primary); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();

        // Assert
        Assert.Same(callback.Replacement, primary);
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(callback.NativeFailure)
                .Number);

        Assert.Same(
            callback.NativeFailure,
            Assert.IsType<MySqlGraphNativeCommandFailure>(boundary.NativeCommandFailure)
                .Exception);

        Assert.True(boundary.FinalTransactionActive);
        Assert.True(boundary.GatesReleased);
    }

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

    /// <summary>
    /// Proves why ADO origin alone cannot establish server abort when driver callbacks execute Host code.
    /// </summary>
    [Theory]
    [MemberData(nameof(DriverProfiles))]
    public async Task ExecuteAsync_DriverInfoCallbackOldError_RequiresActualActivityAndEpochEvidence(
        string target,
        bool trackedRollback
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var oldFailure = await OldAbortAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await ExecuteAsync(context, "INSERT INTO `OriginSentinel` (`Id`,`Value`) VALUES (9,90)", cancellationToken);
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
        var connection = scope.Lease.NativeConnection;
        var triggered = false;
        MySqlErrorCode? warningCode = null;
        MySqlInfoMessageEventHandler callback = (_, eventData) =>
        {
            if (triggered)
            {
                return;
            }

            triggered = true;
            warningCode = eventData.Errors is [var warning]
                ? warning.ErrorCode
                : null;

            if (trackedRollback)
            {
                // WHY: The awaited command invokes this handler before it is unsubscribed and the context leaves scope.
                // ReSharper disable once AccessToDisposedClosure
                context.Database.RollbackTransaction();
            }

            throw oldFailure;
        };

        connection.InfoMessage += callback;

        // Act
        // WHY: This connector observes warnings from command-header OK packets, not SELECT row
        // terminators. A duplicate ignored insert produces that warning without committing the Host.
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphCommand.ExecuteAsync(
            scope.Lease,
            execution,
            "INSERT IGNORE INTO `OriginDuplicates` (`Id`,`Value`) VALUES (1,99)",
            null,
            cancellationToken));

        connection.InfoMessage -= callback;
        var primary = failure ?? throw new InvalidOperationException("The driver callback did not fail.");
        var evidence = boundary.NativeCommandFailure;
        await scope.CompensateAsync(primary, CancellationToken.None);
        MySqlGraphMutationWitness? witness = null;
        var witnessFailure = await Record.ExceptionAsync(async () =>
            witness = await MySqlGraphMutationWitness.CaptureAsync(scope, CancellationToken.None));

        // WHY: The Act phase deliberately closes scope before var active = await
        // MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var active = await MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken);

        // Assert
        Assert.True(triggered);
        Assert.Equal(MySqlErrorCode.DuplicateKeyEntry, warningCode);
        Assert.Same(oldFailure, primary);
        Assert.Same(
            oldFailure,
            Assert.IsType<MySqlGraphNativeCommandFailure>(evidence)
                .Exception);

        Assert.Equal(!trackedRollback, active);

        if (trackedRollback)
        {
            Assert.NotNull(witnessFailure);
            Assert.Null(witness);
        }
        else
        {
            Assert.Null(witnessFailure);
            Assert.True(
                Assert.IsType<MySqlGraphMutationWitness>(witness)
                    .Active);
        }

        Assert.True(boundary.GatesReleased);
        Assert.Null(GraphFailures.Inspect(primary));
    }

    private static async Task ProtectAsync(
        MySqlGraphMutationScope scope,
        CancellationToken cancellationToken
    )
    {
        var context = scope.Lease.Context;
        var metadata = context.Model.FindEntityType(typeof(NativeGraphInstance))
            ?? throw new InvalidOperationException("The native instance table is not mapped.");

        var key = metadata.FindProperty(nameof(NativeGraphInstance.Id))
            ?? throw new InvalidOperationException("The actual native identity is absent.");

        var table = new MySqlGraphMutationTable(metadata, context.GetService<ISqlGenerationHelper>());

        // WHY: Opening captures only the Host frame. Fault probes need a genuine closed InnoDB
        // protection reader and its qualified marker before callbacks or effects can be exercised.
        var read = await MySqlGraphNativeProtectionRead.OpenAsync(
            scope,
            table,
            null,
            new Dictionary<IProperty, object?> { [key] = 7L },
            "PRIMARY",
            MySqlGraphWriterLock.Update,
            cancellationToken);

        await using (read)
        {
            while (await read.Reader.DbDataReader.ReadAsync(cancellationToken))
            {
                scope.Execution.AcquireTransition();
            }
        }

        await read.CompleteAsync(cancellationToken);
    }

    private async Task<NativeDatabase> CreateDatabaseAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await ExecuteAsync(context, "INSERT INTO `OriginRows` (`Id`,`Value`) VALUES (1,1)", cancellationToken);
        await ExecuteAsync(context, "INSERT INTO `OriginOld` (`Id`,`Value`) VALUES (1,1)", cancellationToken);
        await ExecuteAsync(context, "INSERT INTO `OriginDuplicates` (`Id`,`Value`) VALUES (1,1)", cancellationToken);

        return database;
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        Map<OriginRow>("OriginRows");
        Map<OldRow>("OriginOld");
        Map<DuplicateRow>("OriginDuplicates");
        Map<SentinelRow>("OriginSentinel");

        void Map<TRow>(
            string table
        )
            where TRow : class
        {
            var entity = model.Entity<TRow>();
            entity.ToTable(table);
            entity.HasKey("Id");
            entity
                .Property<long>("Id")
                .ValueGeneratedNever();
        }
    }

    private static NativeContext CreateContext(
        NativeDatabase database,
        bool noEvents
    )
    {
        if (!noEvents)
        {
            return database.CreateContext();
        }

        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureOptions(
            options,
            pooling: false,
            reset: true,
            configureServices: static services =>
                services.Replace(ServiceDescriptor.Scoped<IInterceptors, NativeNullInterceptors>()),
            observeSingletons: false);

        var core = options.Options.FindExtension<CoreOptionsExtension>() ?? new CoreOptionsExtension();
        ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(
            core.WithLoggingCacheTime(TimeSpan.FromDays(1)));

        var context = new NativeContext(options.Options)
        {
            Configuration = Configure,
            EngineVersion = database.Target.ServerVersion,
        };

        database.TrackContext(context);

        return context;
    }

    private static async Task OpenSnapshotAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(context, true, cancellationToken);
        await context.Database.ExecuteSqlRawAsync("DO 1", cancellationToken);
    }

    private static async Task<MySqlException> OldAbortAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext();
        await OpenSnapshotAsync(context, cancellationToken);

        if (!database.Target.IsMariaDb)
        {
            await MySqlTestDeadlock.CreateRowsAsync(context, cancellationToken);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        _ = await ScalarAsync(context, "SELECT `Value` FROM `OriginOld` WHERE `Id` = 1", cancellationToken);
        await using var writer = database.CreateContext();
        await writer.Database.ExecuteSqlRawAsync(
            "UPDATE `OriginOld` SET `Value` = `Value` + 1 WHERE `Id` = 1",
            cancellationToken);

        var failure = database.Target.IsMariaDb
            ? await Record.ExceptionAsync(async () => await ScalarAsync(
                context,
                "SELECT `Value` FROM `OriginOld` WHERE `Id` = 1 FOR UPDATE",
                cancellationToken))
            : await MySqlTestDeadlock.AbortHostAsync(
                context,
                writer,
                (sql, callbackCancellationToken) => ExecuteAsync(context, sql, callbackCancellationToken),
                cancellationToken);

        return failure is MySqlException abort
            && abort.Number
            == (database.Target.IsMariaDb
                ? 1020
                : 1213)
                ? abort
                : throw new InvalidOperationException(
                    "The old-error fixture did not produce the actual native abort.",
                    failure);
    }

    private static async Task ExecuteAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    ) => _ = await context.Database.ExecuteSqlRawAsync(sql, cancellationToken);

    private static async Task<long> ScalarAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await context.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = sql;
            var value = await command.ExecuteScalarAsync(cancellationToken);

            return Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }
    }

    private static async Task<int> ExecuteTargetAsync(
        MySqlGraphMutationScope scope,
        GraphExecutionScope execution,
        bool asynchronous,
        CancellationToken cancellationToken,
        string sql = TargetSql
    )
    {
        if (asynchronous)
        {
            return await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, sql, null, cancellationToken);
        }

        var (command, values) = MySqlGraphCommand.Create(scope.Lease, sql);
        using var producer = scope.Lease.BeginCommandExecution();

        // WHY: The sync profile must qualify synchronous command dispatch independently of the async route.
        // ReSharper disable once MethodHasAsyncOverloadWithCancellation
        return command.ExecuteNonQuery(values);
    }

    private static IRelationalCommandDiagnosticsLogger Original(
        NativeContext context
    )
    {
        var logger = context.GetService<IRelationalCommandDiagnosticsLogger>();

        return logger is MySqlGraphHostProofCommandDiagnostics preserving
            ? preserving.Original
            : logger;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OriginRow
    {
        public long Id { get; set; }
        public long Value { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OldRow
    {
        public long Id { get; set; }
        public long Value { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class DuplicateRow
    {
        public long Id { get; set; }
        public long Value { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class SentinelRow
    {
        public long Id { get; set; }
        public long Value { get; set; }
    }

    private sealed class CallbackFailure : DbCommandInterceptor
    {
        private readonly MySqlException _failure;
        private readonly string _profile;

        public CallbackFailure(
            string profile,
            MySqlException failure
        )
        {
            _profile = profile;
            _failure = failure;
        }

        internal bool Armed { get; set; }
        internal bool Triggered { get; private set; }
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override InterceptionResult<DbCommand> CommandCreating(
            CommandCorrelatedEventData eventData,
            InterceptionResult<DbCommand> result
        )
        {
            Fail("creating");

            return result;
        }

        public override DbCommand CommandCreated(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            Fail("created");

            return result;
        }

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            Fail("initialized");

            return result;
        }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result
        )
        {
            Fail("sync-executing");

            return result;
        }

        public override int NonQueryExecuted(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result
        )
        {
            Fail("sync-executed");

            return result;
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken
        )
        {
            await FailAsync("async-executing", "pending-executing", operationCancellationToken: cancellationToken);

            return result;
        }

        public override async ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken
        )
        {
            await FailAsync("async-executed", "pending-executed", operationCancellationToken: cancellationToken);

            return result;
        }

        private void Fail(
            string candidate
        )
        {
            if (Armed
                && !Triggered
                && _profile == candidate)
            {
                Triggered = true;

                throw _failure;
            }
        }

        private async ValueTask FailAsync(
            string immediate,
            string pending,
            CancellationToken operationCancellationToken
        )
        {
            // WHY: The arranged callback fault must retain precedence, including after suspension; request cancellation
            // must not replace this test oracle.

            if (!Armed
                || Triggered
                || (_profile != immediate && _profile != pending))
            {
                return;
            }

            Triggered = true;

            if (_profile == pending)
            {
                Entered.SetResult();
                await Release.Task;
            }

            throw _failure;
        }
    }

    private sealed class RedirectCommand : DbCommandInterceptor
    {
        private readonly DbConnection _foreign;
        private readonly string _profile;

        public RedirectCommand(
            string profile,
            DbConnection foreign
        )
        {
            _profile = profile;
            _foreign = foreign;
        }

        internal bool Armed { get; set; }
        internal bool Triggered { get; private set; }
        internal int ReplacementDisposals { get; private set; }

        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            if (Armed
                && !Triggered
                && _profile == "initialized"
                && result.CommandText == TargetSql)
            {
                Triggered = true;
                var replacement = _foreign.CreateCommand();
                replacement.CommandText = result.CommandText;
                replacement.Disposed += (_, _) => ReplacementDisposals++;

                return replacement;
            }

            return result;
        }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result
        )
        {
            Redirect(command, "sync-executing");

            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken
        )
        {
            Redirect(command, "async-executing");

            return ValueTask.FromResult(result);
        }

        private void Redirect(
            DbCommand command,
            string candidate
        )
        {
            if (Armed
                && !Triggered
                && _profile == candidate
                && command.CommandText == TargetSql)
            {
                Triggered = true;
                command.Transaction = null;
                command.Connection = _foreign;
            }
        }
    }

    private class DecisionsOriginal : MySqlGraphCommandDiagnosticsForwarder
    {
        private readonly IRelationalCommandDiagnosticsLogger _inner;

        public DecisionsOriginal(
            IRelationalCommandDiagnosticsLogger inner
        )
        {
            _inner = inner;
        }

        internal bool LogExecution { get; set; } = true;
        protected override IRelationalCommandDiagnosticsLogger Inner => _inner;

        public override bool ShouldLogCommandCreate(
            DateTimeOffset now
        ) => false;

        public override bool ShouldLogCommandExecute(
            DateTimeOffset now
        ) => LogExecution;
    }

    private sealed class SuppressedFailure : DbCommandInterceptor
    {
        private readonly MySqlException _failure;

        public SuppressedFailure(
            MySqlException failure
        )
        {
            _failure = failure;
        }

        internal bool Suppressed { get; private set; }
        internal bool Executed { get; private set; }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result
        )
        {
            if (command.CommandText == SuppressedSql)
            {
                Suppressed = true;

                return InterceptionResult<int>.SuppressWithResult(7);
            }

            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(NonQueryExecuting(command, eventData, result));

        public override int NonQueryExecuted(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result
        )
        {
            if (command.CommandText == SuppressedSql)
            {
                Executed = true;

                throw _failure;
            }

            return result;
        }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(NonQueryExecuted(command, eventData, result));
    }

    private sealed class ErrorReplacement : DbCommandInterceptor
    {
        internal Exception Replacement { get; } =
            new InvalidOperationException("The Host replaced its Error callback.");

        internal Exception? NativeFailure { get; private set; }

        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken
        )
        {
            if (command.CommandText == DuplicateSql)
            {
                NativeFailure = eventData.Exception;

                throw Replacement;
            }

            return Task.CompletedTask;
        }
    }

    private sealed class PendingErrorOriginal : DecisionsOriginal
    {
        public PendingErrorOriginal(
            IRelationalCommandDiagnosticsLogger inner
        )
            : base(inner) { }

        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int ErrorCalls { get; private set; }
        internal int NativeErrors { get; private set; }

        public override Task CommandErrorAsync(
            IRelationalConnection connection,
            DbCommand command,
            string logCommandText,
            DbContext? context,
            DbCommandMethod executeMethod,
            Guid commandId,
            Guid connectionId,
            Exception exception,
            DateTimeOffset startTime,
            TimeSpan duration,
            CommandSource commandSource,
            CancellationToken cancellationToken
        )
        {
            ErrorCalls++;

            if (exception is MySqlException { Number: 1062 })
            {
                NativeErrors++;
            }

            Entered.TrySetResult();

            return Release.Task;
        }
    }
}
