namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeFaultOriginTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
                    .FromSqlRaw("SELECT `Id`,`Value` FROM `OriginRows` WHERE `Id` = 1 FOR UPDATE")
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
}
