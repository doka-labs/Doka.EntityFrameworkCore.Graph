namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeObservationLifetimeTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Finishes an already-started reader cleanup after its forward demand is canceled.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ObserveCatalogAsync_CanceledDemand_CannotAbandonPendingNativeReaderCleanup(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var demand = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var suspended = new CatalogSuspension("cleanup", cancellationToken);
        await using var context = database.CreateContext(interceptor: suspended);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);

        // WHY: Only the individual read demand is canceled; the outer scope still owns completion and release.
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

        var metadata = RequiredMetadata(context);
        using var range = await AcquireRangeAsync(frame, metadata, cancellationToken);

        // WHY: Capture the token value without capturing its disposable source; later cancellation still reaches it.
        var demandCancellationToken = demand.Token;

        // Act
        var pending = Record
            .ExceptionAsync(() => ObserveCatalogAsync(

                // WHY: The pending catalog task is joined before this frame is disposed.
                // ReSharper disable once AccessToDisposedClosure
                frame,

                // WHY: The catalog task is released and joined before this range is disposed.
                // ReSharper disable once AccessToDisposedClosure
                range,
                metadata,
                demandCancellationToken))
            .AsTask();

        bool completedWhileCleanupPending;
        bool gatesReleasedWhileCleanupPending;

        try
        {
            var entered = await Task
                .WhenAny(pending, suspended.Entered.Task)
                .WaitAsync(cancellationToken);

            if (ReferenceEquals(entered, pending))
            {
                throw new InvalidOperationException(
                    "The native reader did not enter its cleanup callback.",
                    await pending);
            }

            // WHY: The test synchronously interrupts the pending native actor before releasing or inspecting cleanup.
            // ReSharper disable once MethodHasAsyncOverload
            demand.Cancel();
            completedWhileCleanupPending = pending.IsCompleted;
            gatesReleasedWhileCleanupPending = boundary.GatesReleased;
        }
        finally
        {
            suspended.Release.TrySetResult(true);
        }

        var failure = await pending;

        // WHY: Release range before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before var retainedHost = ReferenceEquals(host,
        // context.Database.CurrentTransaction); and the subsequent native-state/cleanup assertions; the using
        // declaration remains a failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var retainedHost = ReferenceEquals(host, context.Database.CurrentTransaction);
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.True(demand.IsCancellationRequested);
        Assert.Equal(demand.Token, suspended.ForwardToken);
        Assert.False(completedWhileCleanupPending);
        Assert.False(gatesReleasedWhileCleanupPending);
        Assert.Null(failure);
        Assert.True(
            Assert.IsType<MySqlDataReader>(suspended.NativeReader)
                .IsClosed);

        Assert.True(boundary.CompletionValidated);
        Assert.True(boundary.GatesReleased);
        Assert.True(retainedHost);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Holds the same native range loan through real catalog callbacks and EF reader cleanup.</summary>
    [Theory]
    [MemberData(nameof(CatalogCases))]
    public async Task ObserveCatalogAsync_HeldRangeCatalogObservation_BlocksSameFrameEffectsThroughReaderCleanup(
        string target,
        string phase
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

        var suspended = new CatalogSuspension(phase, cancellationToken);
        await using var context = database.CreateContext(interceptor: suspended);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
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

        var metadata = RequiredMetadata(context);
        using var range = await AcquireRangeAsync(frame, metadata, cancellationToken);

        // Act
        var pending = Record
            .ExceptionAsync(() => ObserveCatalogAsync(

                // WHY: The pending catalog task is joined before this frame is disposed.
                // ReSharper disable once AccessToDisposedClosure
                frame,

                // WHY: The pending catalog task is joined before this range is explicitly disposed.
                // ReSharper disable once AccessToDisposedClosure
                range,
                metadata,
                cancellationToken))
            .AsTask();

        var entered = await Task
            .WhenAny(pending, suspended.Entered.Task)
            .WaitAsync(cancellationToken);

        if (ReferenceEquals(entered, pending))
        {
            throw new InvalidOperationException(
                "The actual native catalog did not reach its suspended callback.",
                await pending);
        }

        var effect = Record.Exception(boundary.RecordPossibleEffect);
        var disposal = Record

            // WHY: The competing lifecycle actor and pending observation are both awaited before final resource
            // teardown.
            // WHY: The Act phase deliberately closes frame before .AsTask(); and the subsequent native-state/cleanup
            // assertions; the using declaration remains a failure-path owner if the Act phase throws.
            // ReSharper disable once AccessToDisposedClosure
            // ReSharper disable once DisposeOnUsingVariable
            .ExceptionAsync(async () => await frame.DisposeAsync())
            .AsTask();

        var rejectedBeforeRelease = disposal.IsCompleted;
        var gatesWhilePending = boundary.GatesReleased;
        var effectsWhilePending = boundary.EffectsMayHaveDispatched;
        var markerReleasedWhilePending = boundary.MarkerReleased;
        suspended.Release.TrySetResult(true);
        var observationFailure = await pending;
        var disposalFailure = await disposal;
        var readyEffect = Record.Exception(frame.RequireEffectBoundary);

        // WHY: Release range before the following parent proof/frame finalization (await
        // frame.CompleteAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        range.Dispose();
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before await host.RollbackAsync(cancellationToken); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        await host.RollbackAsync(cancellationToken);

        // Assert
        Assert.True(rejectedBeforeRelease);
        Assert.Equal(1, suspended.Calls);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(effect)
                .Reason);

        Assert.IsType<InvalidOperationException>(disposalFailure);
        Assert.False(gatesWhilePending);
        Assert.False(effectsWhilePending);
        Assert.False(markerReleasedWhilePending);
        Assert.Null(observationFailure);
        Assert.Null(readyEffect);
        Assert.True(
            Assert.IsType<MySqlDataReader>(suspended.NativeReader)
                .IsClosed);

        Assert.True(boundary.CompletionValidated);
        Assert.True(boundary.GatesReleased);
        Assert.False(boundary.EffectsMayHaveDispatched);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
