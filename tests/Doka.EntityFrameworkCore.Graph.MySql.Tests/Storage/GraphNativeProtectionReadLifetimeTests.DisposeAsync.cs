namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeProtectionReadLifetimeTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Keeps cleanup and its closed-reader handoff under the same actual pending producer.</summary>
    [Theory]
    [MemberData(nameof(CleanupCases))]
    public async Task DisposeAsync_CleanupAndClosedNativeReader_KeepTheSameOwnerUntilCompletion(
        string target,
        string action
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

        var suspended = new ProtectionSuspension("cleanup", cancellationToken);
        await using var context = database.CreateContext(interceptor: suspended);
        await using var host = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var boundary = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(702L)
                .Binding,
            execution,
            boundary,
            cancellationToken);

        var metadata = context.Model.FindEntityType(typeof(NativeGraphInstance))
            ?? throw new InvalidOperationException("The actual native instance table is absent.");

        var key = metadata.FindProperty(nameof(NativeGraphInstance.Id))
            ?? throw new InvalidOperationException("The actual native instance locator is absent.");

        var prefix = new Dictionary<IProperty, object?> { [key] = 702L };
        using var range = await MySqlGraphPhysicalSource.AcquireAsync(frame, metadata, prefix, cancellationToken);
        var readyBeforeObservation = boundary.HasQualifiedRollbackMarker;
        var closedBeforeObservation = database.Probe.OpenReaders == 0;
        var primary = new IOException("The callback attempted compensation during actual reader cleanup.");
        suspended.TableAddress = range.Table.Address;
        suspended.Armed = true;
        var read = await MySqlGraphNativeProtectionRead.OpenAsync(
            frame,
            range.Table,
            null,
            prefix,
            "PRIMARY",
            MySqlGraphWriterLock.Update,
            cancellationToken);

        var native = read.RequireNativeReader();

        while (await native.ReadAsync(cancellationToken))
        {
            execution.AcquireTransition();
        }

        // Act
        var pending = Record
            .ExceptionAsync(async () => await read.DisposeAsync())
            .AsTask();

        var entered = await Task
            .WhenAny(pending, suspended.Entered.Task)
            .WaitAsync(cancellationToken);

        if (ReferenceEquals(entered, pending))
        {
            throw new InvalidOperationException("Original native cleanup missed its actual callback.", await pending);
        }

        var reentrant = Record
            .ExceptionAsync(async () => await read.DisposeAsync())
            .AsTask();

        var reentrantCompletedBeforeRelease = reentrant.IsCompleted;
        var cleanupCompletedBeforeRelease = pending.IsCompleted;
        var attempt = Record
            .ExceptionAsync(async () =>
            {
                switch (action)
                {
                    case "effect":
                        boundary.RecordPossibleEffect();
                        break;
                    case "complete":
                        // WHY: Both the pending read and competing lifecycle actor are awaited before final resource
                        // teardown.
                        // ReSharper disable once AccessToDisposedClosure
                        await frame.CompleteAsync(cancellationToken);
                        break;
                    case "compensate":
                        // WHY: Both the pending read and competing lifecycle actor are awaited before final resource
                        // teardown.
                        // ReSharper disable once AccessToDisposedClosure
                        await frame.CompensateAsync(primary, cancellationToken);
                        break;
                    case "dispose":
                        // WHY: Both the pending read and competing lifecycle actor are awaited before final resource
                        // teardown.
                        // WHY: Frame is explicitly released at the selected test transition and again on the final
                        // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path
                        // using owner.
                        // ReSharper disable once AccessToDisposedClosure
                        // ReSharper disable once DisposeOnUsingVariable
                        await frame.DisposeAsync();
                        break;
                    default:
                        throw new InvalidOperationException("The actual lifecycle action is absent.");
                }
            })
            .AsTask();

        var completedBeforeRelease = attempt.IsCompleted;
        var releasedWhilePending = boundary.GatesReleased;
        var markerReleasedWhilePending = boundary.MarkerReleased;
        var effectsWhilePending = boundary.EffectsMayHaveDispatched;
        var primaryWhilePending = boundary.PrimaryFailure;
        suspended.Release.TrySetResult(true);
        var cleanupFailure = await pending;
        var reentrantFailure = await reentrant;
        var attemptFailure = await attempt;
        var closedBeforeCompletion = native.IsClosed && database.Probe.OpenReaders == 0;
        var closedEffectFailure = Record.Exception(boundary.RecordPossibleEffect);
        var effectsBeforeCompletion = boundary.EffectsMayHaveDispatched;
        var completionFailure = await Record.ExceptionAsync(async () => await read.CompleteAsync(cancellationToken));

        // WHY: The Act phase deliberately closes range before Exception? finalizationFailure = null; and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        Exception? finalizationFailure = null;

        if (!boundary.GatesReleased)
        {
            finalizationFailure = await Record.ExceptionAsync(async () =>
            {
                if (completionFailure is null
                    && boundary.PrimaryFailure is null)
                {
                    await frame.CompleteAsync(cancellationToken);
                }
                else
                {
                    await frame.CompensateAsync(
                        boundary.PrimaryFailure ?? completionFailure ?? primary,
                        CancellationToken.None);
                }
            });
        }

        // WHY: This explicit frame.DisposeAsync call is the lifecycle action whose completion/failure or immediate
        // rejection is observed; lexical cleanup cannot replace that timed test action.
        // ReSharper disable once DisposeOnUsingVariable
        var disposalFailure = await Record.ExceptionAsync(async () => await frame.DisposeAsync());
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.True(readyBeforeObservation);
        Assert.True(closedBeforeObservation);
        Assert.True(suspended.NativeCommand);
        Assert.Equal(1, suspended.Calls);
        Assert.Same(native, suspended.NativeReader);
        Assert.False(cleanupCompletedBeforeRelease);
        Assert.True(reentrantCompletedBeforeRelease);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(reentrantFailure)
                .Reason);

        Assert.True(completedBeforeRelease);
        Assert.False(releasedWhilePending);
        Assert.False(markerReleasedWhilePending);
        Assert.False(effectsWhilePending);
        Assert.Null(primaryWhilePending);

        if (action == "effect")
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(attemptFailure)
                    .Reason);
        }
        else
        {
            Assert.IsType<InvalidOperationException>(attemptFailure);
        }

        Assert.Null(cleanupFailure);
        Assert.True(closedBeforeCompletion);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(closedEffectFailure)
                .Reason);

        Assert.False(effectsBeforeCompletion);
        Assert.Null(completionFailure);
        Assert.Null(finalizationFailure);
        Assert.Null(disposalFailure);
        Assert.True(boundary.GatesReleased);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
