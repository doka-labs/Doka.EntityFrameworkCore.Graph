namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofGeneratedCaptureTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_EmptyIndex_PreservesExactExecutorArgumentsResultsAndAsyncTask(
        bool asynchronous
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture(selected: false);
        var wrapper = fixture.Context.GetService<IBatchExecutor>();
        var original = fixture.Executor;
        var connection = fixture.Context.GetService<IRelationalConnection>();
        var batches = Array.Empty<ModificationCommandBatch>();
        var cancellationToken = TestContext.Current.CancellationToken;
        Task<int>? task = null;

        // Act
        var value = asynchronous
            ? await (task = wrapper.ExecuteAsync(batches, connection, cancellationToken))

            // WHY: This theory must exercise both synchronous and asynchronous wrappers independently.
            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            : wrapper.Execute(batches, connection);

        // Assert
        Assert.Equal(17, value);
        Assert.Equal(1, original.Calls);
        Assert.Same(batches, original.Batches);
        Assert.Same(connection, original.Connection);

        if (asynchronous)
        {
            Assert.Same(original.ResultTask, task);
            Assert.Equal(cancellationToken, original.Token);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_AnUnresolvedRequiredOutput_NeverPublishesPartialCapture(
        bool asynchronous
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var owner = new HostProofTestOwner();
        using var attempt = fixture.Prepare(
            [call.Node],
            owner: owner,
            outputs: null,
            limit: 16,
            cancellationToken: TestContext.Current.CancellationToken);

        attempt.BindWriteSet(call.Entries, call.Adapter);
        var executor = fixture.Context.GetService<IBatchExecutor>();
        var connection = fixture.Context.GetService<IRelationalConnection>();

        // Act
        var error = asynchronous
            ? await Record.ExceptionAsync(() => executor.ExecuteAsync(
                [],
                connection,
                TestContext.Current.CancellationToken))
            : Record.Exception(() => executor.Execute([], connection));

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var captureError = Record.Exception(() => attempt.CapturedOutputs);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Same(error, owner.Primary);
        Assert.IsType<InvalidOperationException>(captureError);
        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(1, owner.Begins);
        Assert.Equal(1, owner.Ends);
        Assert.Equal(0, attempt.Execution.RetainedRecords);
        Assert.Empty(owner.Cleanup);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_Exact_CaptureBudgetIsReservedBeforeMaterializationAndReleasedOnFailure(
        bool enough
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var property = StorageOutput(fixture, call.Node)
            .Metadata;

        var owner = new HostProofTestOwner();
        using var attempt = fixture.Prepare(
            [call.Node],
            limit: enough
                ? 2
                : 1,
            owner: owner,
            outputs: null,
            cancellationToken: TestContext.Current.CancellationToken);

        attempt.BindWriteSet(call.Entries, call.Adapter);
        fixture.Executor.BeforeReturn = () => call.Node.SetStoreGeneratedValue(property, 42L);
        var executor = fixture.Context.GetService<IBatchExecutor>();
        var connection = fixture.Context.GetService<IRelationalConnection>();

        // Act
        var error = await Record.ExceptionAsync(() => executor.ExecuteAsync(
            [],
            connection,
            TestContext.Current.CancellationToken));

        var retained = attempt.Execution.RetainedRecords;

        // WHY: Dispose the generated-output attempt before checking its captured-output visibility and retained-state
        // release.
        // ReSharper disable once DisposeOnUsingVariable
        attempt.Dispose();

        // Assert
        if (enough)
        {
            Assert.Null(error);
            Assert.Equal(2, retained);
        }
        else
        {
            Assert.IsType<GraphBudgetExceededException>(error);
            Assert.Same(error, owner.Primary);
            Assert.Equal(0, retained);
        }

        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(1, owner.Ends);
        Assert.Equal(0, attempt.Execution.RetainedRecords);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_CancellationAfterInnerExecution_KeepsTheExactTokenAndClosesTheChild(
        bool asynchronous
    )
    {
        // Arrange
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var owner = new HostProofTestOwner();
        using var attempt = fixture.Prepare(
            [call.Node],
            owner: owner,
            outputs: null,
            limit: 16,
            cancellationToken: operation.Token);

        attempt.BindWriteSet(call.Entries, call.Adapter);
        fixture.Executor.BeforeReturn = operation.Cancel;
        var executor = fixture.Context.GetService<IBatchExecutor>();
        var connection = fixture.Context.GetService<IRelationalConnection>();

        // Act
        var error = asynchronous
            ? await Record.ExceptionAsync(() => executor.ExecuteAsync([], connection, operation.Token))
            : Record.Exception(() => executor.Execute([], connection));

        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var captureError = Record.Exception(() => attempt.CapturedOutputs);

        // Assert
        Assert.Equal(
            operation.Token,
            Assert.IsType<OperationCanceledException>(error)
                .CancellationToken);

        Assert.Same(error, owner.Primary);
        Assert.IsType<InvalidOperationException>(captureError);
        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(1, owner.Ends);
        Assert.Equal(0, attempt.Execution.RetainedRecords);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_NativeFailure_RemainsPrimaryWhenChildReleaseIndependentlyFails(
        bool asynchronous
    )
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var primary = new InvalidOperationException("Native execution failed.");
        var cleanup = new InvalidOperationException("Child lending cleanup failed.");
        var owner = new HostProofTestOwner { EndFailure = cleanup };
        using var attempt = fixture.Prepare(
            [call.Node],
            owner: owner,
            outputs: null,
            limit: 16,
            cancellationToken: TestContext.Current.CancellationToken);

        attempt.BindWriteSet(call.Entries, call.Adapter);
        fixture.Executor.BeforeReturn = () => throw primary;
        var executor = fixture.Context.GetService<IBatchExecutor>();
        var connection = fixture.Context.GetService<IRelationalConnection>();

        // Act
        var error = asynchronous
            ? await Record.ExceptionAsync(() => executor.ExecuteAsync(
                [],
                connection,
                TestContext.Current.CancellationToken))
            : Record.Exception(() => executor.Execute([], connection));

        // Assert
        Assert.Same(primary, error);
        Assert.Same(primary, owner.Primary);
        Assert.Same(cleanup, Assert.Single(owner.Cleanup));
        Assert.Equal(1, owner.Begins);
        Assert.Equal(1, owner.Ends);
        Assert.Equal(0, attempt.Execution.RetainedRecords);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task ExecuteAsync_Async_CaptureWaitsForActualInnerCompletionAndASuccessfulPassCannotReplay()
    {
        // Arrange
        using var fixture = new HostProofTestFixture();
        var call = fixture.AddNode();
        var property = StorageOutput(fixture, call.Node)
            .Metadata;

        using var attempt = fixture.Prepare(
            [call.Node],
            outputs: null,
            limit: 16,
            owner: null,
            cancellationToken: TestContext.Current.CancellationToken);

        attempt.BindWriteSet(call.Entries, call.Adapter);
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Executor.ResultTask = completion.Task;
        var executor = fixture.Context.GetService<IBatchExecutor>();
        var connection = fixture.Context.GetService<IRelationalConnection>();
        Task<int>? pending = null;

        // Act
        Exception? before;
        bool completedEarly;
        int result;

        try
        {
            pending = executor.ExecuteAsync([], connection, TestContext.Current.CancellationToken);
            completedEarly = pending.IsCompleted;

            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            before = Record.Exception(() => attempt.CapturedOutputs);
            call.Node.SetStoreGeneratedValue(property, 42L);
            completion.SetResult(19);
            result = await pending;
        }
        finally
        {
            completion.TrySetCanceled(TestContext.Current.CancellationToken);

            if (pending is not null)
            {
                _ = await Record.ExceptionAsync(() => pending);
            }
        }

        var replay = Record.Exception(() => executor.Execute([], connection));

        // Assert
        Assert.False(completedEarly);
        Assert.IsType<InvalidOperationException>(before);
        Assert.Equal(19, result);
        Assert.Equal(42L, Assert.IsType<long>(attempt.CapturedOutputs[0]));
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(replay)
                .Reason);

        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
