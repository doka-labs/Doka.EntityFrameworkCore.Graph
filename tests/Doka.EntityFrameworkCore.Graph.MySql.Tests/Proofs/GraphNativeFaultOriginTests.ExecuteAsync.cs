namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeFaultOriginTests
{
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

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
        var witnessFailure = await Record.ExceptionAsync(async ()
            => witness = await MySqlGraphMutationWitness.CaptureAsync(scope, CancellationToken.None));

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
}
