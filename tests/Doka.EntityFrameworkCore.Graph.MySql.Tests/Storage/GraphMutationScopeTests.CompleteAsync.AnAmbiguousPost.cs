namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationScopeTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompleteAsync_AnAmbiguousPost_ReleaseFaultDoesNotCertifyAMissingRollbackMarker(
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
        faults.FailAfterRelease = true;

        // Act
        var primary = await Record.ExceptionAsync(async () => await scope.CompleteAsync(cancellationToken));
        await scope.CompensateAsync(primary!, cancellationToken);

        // WHY: The Act phase deliberately closes scope before var remaining = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var remaining = await ReadRelationAsync(context, cancellationToken);

        // Assert
        Assert.Same(faults.ReleaseFailure, primary);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.False(facts.CompletionValidated);
        Assert.False(facts.MarkerRolledBack);
        Assert.False(facts.MarkerReleased);
        Assert.True(facts.FinalTransactionActive);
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
        Assert.True(facts.GatesReleased);
        Assert.Null(GraphFailures.Inspect(primary!));
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CompleteAsync_APendingRealMarker_ReleaseCannotBeDisposedOrUnlockAnotherOwner(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        var barrier = new MarkerBarrier();
        await using var context = database.CreateContext(interceptor: barrier);
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        var binding = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Binding;

        await using var scope = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);
        await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);
        using var overlapCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Exception? schedule = null;
        Task<Exception?>? disposal = null;
        Task<Exception?>? overlapProbe = null;
        var rejectedImmediately = false;
        var overlapRejectedImmediately = false;
        var earlyGateRelease = false;

        // Act
        var completing = scope.CompleteAsync(cancellationToken);

        try
        {
            var reached = await Task
                .WhenAny(completing, barrier.Reached)
                .WaitAsync(cancellationToken);

            if (!ReferenceEquals(reached, barrier.Reached))
            {
                await completing;
                throw new InvalidOperationException("The native marker release did not reach its callback.");
            }

            disposal = Record

                // WHY: The barrier is released and all probe tasks are drained before the scope, host and token source
                // dispose.
                // WHY: Scope is explicitly released at the selected test transition and again on the final
                // cleanup/idempotence path (2 source call sites); keep the transition and the failure-path using
                // owner.
                // ReSharper disable once AccessToDisposedClosure
                // ReSharper disable once DisposeOnUsingVariable
                .ExceptionAsync(async () => await scope.DisposeAsync())
                .AsTask();

            rejectedImmediately = disposal.IsCompleted;
            earlyGateRelease = facts.GatesReleased;
            overlapProbe = Record
                .ExceptionAsync(async () =>
                {
                    await using var unexpected = await MySqlGraphSessionLease.OpenAsync(
                        binding.Rental,
                        execution,

                        // WHY: The barrier is released and all probe tasks are drained before the scope, host and token
                        // source dispose.
                        // ReSharper disable once AccessToDisposedClosure
                        host,

                        // WHY: The barrier is released and all probe tasks are drained before the scope, host and token
                        // source dispose.
                        // ReSharper disable once AccessToDisposedClosure
                        overlapCancellation.Token);
                })
                .AsTask();

            overlapRejectedImmediately = overlapProbe.IsCompleted;
        }
        catch (Exception failure)
        {
            schedule = failure;
        }
        finally
        {
            // WHY: Release before joining either owner even if the contract regresses, preventing self-dependency.
            barrier.Release();
        }

        var completionError = await Record.ExceptionAsync(() => completing);
        var disposalError = disposal is null
            ? null
            : await disposal;

        // WHY: This explicit scope.DisposeAsync call is the lifecycle action whose completion/failure or immediate
        // rejection is observed; lexical cleanup cannot replace that timed test action.
        // ReSharper disable once DisposeOnUsingVariable
        var finalDisposalError = await Record.ExceptionAsync(async () => await scope.DisposeAsync());

        if (overlapProbe is { IsCompleted: false })
        {
            // WHY: Even a regressed queue that has not resumed after gate release must drain.
            // The lease factory compensates cancellation before publishing an acquired owner.
            await overlapCancellation.CancelAsync();
        }

        // WHY: A regressed queuing probe can acquire only after the original gates are released.
        // Its own await-using still disposes that unexpected owner before this test asserts failure.
        var overlap = overlapProbe is null
            ? null
            : await overlapProbe;

        var own = await ReadRelationAsync(context, cancellationToken);

        // Assert
        Assert.Null(schedule);
        Assert.True(rejectedImmediately);
        Assert.IsType<InvalidOperationException>(disposalError);
        Assert.Null(completionError);
        Assert.Null(finalDisposalError);
        Assert.False(earlyGateRelease);
        Assert.True(overlapRejectedImmediately);
        Assert.Equal(
            GraphQueryFailureReason.OverlappingOperation,
            Assert.IsType<GraphQueryException>(overlap)
                .Reason);

        Assert.True(facts.CompletionValidated);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal((11L, 2L, 1L), own);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(Interruptions))]
    public async Task CompleteAsync_AFailedCompletionCheckpoint_RetainsItsPrimaryForFallbackCompensation(
        string target,
        bool cancel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var clock = new MutationClock();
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

        if (cancel)
        {
            await operation.CancelAsync();
        }
        else
        {
            clock.Expire();
        }

        // Act
        var primary = await Record.ExceptionAsync(async () => await scope.CompleteAsync(cancellationToken));

        // WHY: The Act phase deliberately closes scope before var restored = await ReadRelationAsync(context,
        // cancellationToken); and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await scope.DisposeAsync();
        var restored = await ReadRelationAsync(context, cancellationToken);

        // Assert
        if (cancel)
        {
            Assert.IsType<OperationCanceledException>(primary, exactMatch: false);
        }
        else
        {
            Assert.True(execution.IsOwnedBudgetFailure(Assert.IsType<GraphBudgetExceededException>(primary)));
        }

        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.CloseCompleted);
        Assert.True(facts.GatesReleased);
        Assert.False(facts.CompletionValidated);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal((11L, 1L, 1L), restored);
    }
}
