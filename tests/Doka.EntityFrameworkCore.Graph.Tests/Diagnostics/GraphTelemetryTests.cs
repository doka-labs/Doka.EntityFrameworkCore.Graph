namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks actual native diagnostic ownership, outcomes and listener privacy boundaries.</summary>
[Collection(GraphTelemetryIsolation.Name)]
public sealed class GraphTelemetryTests
{
    /// <summary>Both ordinary and observed dispatch forward the caller's exact operation token.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_Dispatch_ForwardsTheOriginalTokenWithAndWithoutObservation(
        bool observed
    )
    {
        // Arrange
        using var listener = observed
            ? new GraphTelemetryProbe()
            : null;

        using var cancellation = new CancellationTokenSource();
        var cancellationToken = cancellation.Token;

        // Act
        var forwarded = await GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Path,
            "Microsoft.EntityFrameworkCore.Sqlite",
            cancellationToken,
            static (expectedCancellationToken, operationCancellationToken) =>
                Task.FromResult(expectedCancellationToken == operationCancellationToken),
            null,
            cancellationToken);

        // Assert
        Assert.True(forwarded);
    }

    /// <summary>Disabled diagnostics returns the original Task and installs no ambient graph activity.</summary>
    [Fact]
    public void RunAsync_NoListener_RetainsTheOriginalTaskAndExecution()
    {
        // Arrange
        var original = Task.FromResult(17);
        var before = Activity.Current;

        // Act
        var result = GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Reachability,
            "Doka.EntityFrameworkCore.MySql",
            original,
            static (task, operationCancellationToken) =>
                task,
            null,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Same(original, result);
        Assert.Same(before, Activity.Current);
    }

    /// <summary>A Host sampling decision of None does not create an observation owner.</summary>
    [Fact]
    public void Begin_UnsampledTraceWithoutMetrics_CreatesNoObservation()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe(sampled: false, metrics: false);

        // Act
        using var observation = GraphOperationDiagnostics.Begin(
            GraphTelemetryOperation.Path,
            "Microsoft.EntityFrameworkCore.Sqlite");

        // Assert
        Assert.Null(observation);
        Assert.Empty(listener.Activities);
        Assert.Empty(listener.Measurements);
    }

    /// <summary>Observed execution has fixed dimensions and never copies input or exception text.</summary>
    [Fact]
    public async Task RunAsync_Failure_PreservesIdentityWithoutDisclosingRequestOrExceptionPayload()
    {
        // Arrange
        const string secret = "private-node-password-tenant-connection";
        using var listener = new GraphTelemetryProbe();
        var original = new InvalidOperationException(secret);

        // Act
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GraphOperationDiagnostics.RunAsync(
                GraphTelemetryOperation.EdgeEnsure,
                secret,
                original,
                static (error, operationCancellationToken) =>
                    Task.FromException<int>(error),
                null,
                TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(original, failure);
        var activity = Assert.Single(listener.Activities);
        Assert.Equal("graph.mutation.edge_ensure", activity.OperationName);
        Assert.Equal("unspecified", activity.GetTagItem("graph.provider"));
        Assert.Equal("failed", activity.GetTagItem("graph.outcome"));
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
        Assert.Null(activity.StatusDescription);
        Assert.Empty(activity.Events);
        Assert.DoesNotContain(secret, string.Join(" ", activity.TagObjects.Select(pair => pair.Value)));
        Assert.DoesNotContain(
            secret,
            string.Join(
                " ",
                listener
                    .Measurements
                    .SelectMany(item => item.Tags)
                    .Select(pair => pair.Value)));
    }

    /// <summary>Cleanup and rollback dimensions come only from a completed original boundary.</summary>
    [Fact]
    public async Task RunAsync_CompletedFailureMetadata_IsObservedWithoutWrappingTheFailure()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();
        var primary = new IOException("native request");
        var cleanup = new InvalidOperationException("native cleanup");

        // Act
        var failure = await Assert.ThrowsAsync<IOException>(() => GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Group,
            "Doka.EntityFrameworkCore.MySql",
            (primary, cleanup),
            static (state, operationCancellationToken) =>
            {
                GraphFailures.AttachCompletedBoundary(
                    state.primary,
                    GraphRollbackDisposition.HostRollbackRequired,
                    [state.cleanup]);

                GraphOperationDiagnostics.RecordCompletedBoundary(state.primary);

                return Task.FromException<int>(state.primary);
            },
            null,
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(primary, failure);
        var activity = Assert.Single(listener.Activities);
        Assert.Equal("host_rollback_required", activity.GetTagItem("graph.rollback"));
        Assert.Equal(true, activity.GetTagItem("graph.cleanup_failed"));
        Assert.Same(cleanup, Assert.Single(GraphFailures.Inspect(primary)!.CleanupFailures));
    }

    /// <summary>A reused exception's earlier annotation cannot describe the current read failure.</summary>
    [Fact]
    public async Task RunAsync_OldRollbackAnnotation_IsNotReportedAsACurrentBoundary()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();
        var reused = new IOException("reused Host error");
        GraphFailures.AttachCompletedBoundary(reused, GraphRollbackDisposition.ScopeRolledBackHostUsable, []);

        // Act
        var failure = await Assert.ThrowsAsync<IOException>(() => GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Reachability,
            "Microsoft.EntityFrameworkCore.Sqlite",
            reused,
            static (error, operationCancellationToken) =>
                Task.FromException<bool>(error),
            null,
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(reused, failure);
        var activity = Assert.Single(listener.Activities);
        Assert.Equal("failed", activity.GetTagItem("graph.outcome"));
        Assert.Null(activity.GetTagItem("graph.rollback"));
        Assert.Null(activity.GetTagItem("graph.cleanup_failed"));
    }

    /// <summary>A normal exploratory return retains its explicit incomplete outcome and budget.</summary>
    [Theory]
    [InlineData(GraphStopReason.ElapsedTimeLimit, "elapsed_time")]
    [InlineData(GraphStopReason.TransitionLimit, "transitions")]
    [InlineData(GraphStopReason.RetainedStateLimit, "retained_states")]
    public async Task RunAsync_ExplicitExploration_StopIsPartialInTraceAndMetrics(
        GraphStopReason stop,
        string expectedBudget
    )
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();

        // Act
        var result = await GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.CostPath,
            "Npgsql.EntityFrameworkCore.PostgreSQL",
            stop,
            static (reason, operationCancellationToken) =>
            {
                operationCancellationToken.ThrowIfCancellationRequested();

                return Task.FromResult(reason);
            },
            static reason => reason,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(stop, result);
        var activity = Assert.Single(listener.Activities);
        Assert.Equal("partial", activity.GetTagItem("graph.outcome"));
        Assert.Equal(expectedBudget, activity.GetTagItem("graph.budget"));
        var count = Assert.Single(
            listener.Measurements,
            item => item.Name == GraphTelemetry.OperationsInstrumentName);

        Assert.Equal(1, count.Value);
        Assert.Contains(
            count.Tags,

            // WHY: Equals retains object dispatch for tag values; a constant pattern restricts their type.
            // ReSharper disable once MergeIntoPattern
            tag => tag.Key is "graph.outcome" && Equals(tag.Value, "partial"));

        Assert.Contains(count.Tags, tag => tag.Key == "graph.budget" && Equals(tag.Value, expectedBudget));
    }

    /// <summary>Exact exhaustion remains a failed request rather than an exploratory success.</summary>
    [Fact]
    public async Task RunAsync_ExactBudgetFailure_RetainsItsOriginalStop()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxExaminedTransitions = 0 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var failure = await Assert.ThrowsAsync<GraphBudgetExceededException>(() =>
            GraphOperationDiagnostics.RunAsync(
                GraphTelemetryOperation.Reachability,
                "Microsoft.EntityFrameworkCore.Sqlite",
                execution,
                static (scope, operationCancellationToken) =>
                {
                    scope.AcquireTransition();

                    return Task.FromResult(false);
                },
                null,
                TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(GraphStopReason.TransitionLimit, failure.StopReason);
        var activity = Assert.Single(listener.Activities);
        Assert.Equal("budget_exceeded", activity.GetTagItem("graph.outcome"));
        Assert.Equal("transitions", activity.GetTagItem("graph.budget"));
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
    }

    /// <summary>Cancellation retains the original token and is distinct from a budget stop.</summary>
    [Fact]
    public async Task RunAsync_Cancellation_IsNotAnEmptyOrCompletedResult()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            GraphOperationDiagnostics.RunAsync(
                GraphTelemetryOperation.Journey,
                "Microsoft.EntityFrameworkCore.Sqlite",
                0,
                static (_, operationCancellationToken) =>
                    Task.FromCanceled<int>(operationCancellationToken),
                null,
                cancellation.Token));

        // Assert
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        var activity = Assert.Single(listener.Activities);
        Assert.Equal("cancelled", activity.GetTagItem("graph.outcome"));
        Assert.Null(activity.GetTagItem("graph.budget"));
    }

    /// <summary>One logical group owns its nested operations and emits one terminal measurement.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_NestedGroupActions_ShareOneObservedLifetime(
        bool sampled
    )
    {
        // Arrange
        using var listener = new GraphTelemetryProbe(sampled);

        // Act
        var result = await GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Group,
            "Microsoft.EntityFrameworkCore.Sqlite",
            5,
            static (value, operationCancellationToken) =>
                GraphOperationDiagnostics.RunAsync(
                    GraphTelemetryOperation.EdgeEnsure,
                    "Microsoft.EntityFrameworkCore.Sqlite",
                    value,
                    static (child, childCancellationToken) =>
                    {
                        childCancellationToken.ThrowIfCancellationRequested();

                        return Task.FromResult(child + 1);
                    },
                    null,
                    operationCancellationToken),
            null,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(6, result);

        if (sampled)
        {
            Assert.Equal(
                "graph.mutation.group",
                Assert.Single(listener.Activities)
                    .OperationName);
        }
        else
        {
            Assert.Empty(listener.Activities);
        }

        Assert.Single(listener.Measurements, item => item.Name == GraphTelemetry.OperationsInstrumentName);
    }

    /// <summary>A pending graph operation never replaces the caller's current Activity.</summary>
    [Fact]
    public async Task RunAsync_AsynchronousLifetime_PreservesTheCallersAmbientActivity()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();
        using var host = new Activity("host").Start();
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource<Activity?>(TaskCreationOptions.RunContinuationsAsynchronously);

        // Act
        var pending = GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Path,
            "Microsoft.EntityFrameworkCore.Sqlite",
            (release, entered),
            static async (state, operationCancellationToken) =>
            {
                state.entered.SetResult(Activity.Current);

                var result = await state.release.Task.ConfigureAwait(false);
                operationCancellationToken.ThrowIfCancellationRequested();

                return result;
            },
            null,
            TestContext.Current.CancellationToken);

        var callerDuring = Activity.Current;
        var active = await entered.Task;
        release.SetResult(12);
        var result = await pending;

        // Assert
        Assert.Same(host, callerDuring);
        Assert.Same(host, Activity.Current);
        Assert.NotNull(active);
        Assert.Equal("graph.query.path", active.OperationName);
        Assert.Equal(host.TraceId, active.TraceId);
        Assert.Equal(12, result);
        Assert.Single(listener.Activities);
    }

    /// <summary>A context captured before completion cannot suppress a later independent operation.</summary>
    [Fact]
    public async Task Complete_DisposedOwnerInACapturedContext_DoesNotHideALaterOperation()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();
        using var original = GraphOperationDiagnostics.Begin(
            GraphTelemetryOperation.Group,
            "Microsoft.EntityFrameworkCore.Sqlite");

        var captured = ExecutionContext.Capture();
        Task<int>? resumed = null;

        // Act
        original!.Complete(null);

        // WHY: Dispose the completed original observation before resuming a captured ExecutionContext to prove it
        // cannot hide a later independent operation.
        // ReSharper disable once DisposeOnUsingVariable
        original.Dispose();
        ExecutionContext.Run(
            captured!,
            _ => resumed = GraphOperationDiagnostics.RunAsync(
                GraphTelemetryOperation.Path,
                "Microsoft.EntityFrameworkCore.Sqlite",
                9,
                static (value, operationCancellationToken) =>
                {
                    operationCancellationToken.ThrowIfCancellationRequested();

                    return Task.FromResult(value);
                },
                null,
                TestContext.Current.CancellationToken),
            null);

        var result = await resumed!;

        // Assert
        Assert.Equal(9, result);
        Assert.Equal(
            ["graph.mutation.group", "graph.query.path"],
            listener.Activities.Select(activity => activity.OperationName));

        Assert.Equal(2, listener.Measurements.Count(item => item.Name == GraphTelemetry.OperationsInstrumentName));
    }

    /// <summary>Throwing start/stop observers cannot leave an owned Activity current in the caller.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Begin_ThrowingActivityCallbacks_PreserveDirectScopeOwnership(
        bool failStarted,
        bool failStopped
    )
    {
        // Arrange
        using var host = new Activity("Host scope").Start();
        using var listener = new GraphTelemetryProbe();
        using var failing = new GraphTelemetryThrowingListener(failStarted, failStopped);

        // Act
        using var observation = GraphOperationDiagnostics.Begin(
            GraphTelemetryOperation.Path,
            "Microsoft.EntityFrameworkCore.Sqlite");

        var executing = Activity.Current;
        observation?.Complete(null);

        // WHY: Stop and dispose the observation before capturing Activity.Current to prove the Host activity is
        // restored even if listeners fail.
        // ReSharper disable once DisposeOnUsingVariable
        observation?.Dispose();
        var restored = Activity.Current;

        // Assert
        Assert.Same(
            failStarted
                ? host
                : failing.Started,
            executing);

        Assert.Same(host, restored);
        Assert.NotNull(failing.Started);
        Assert.Same(failing.Started, failing.Stopped);
        Assert.True(failing.Started.IsStopped);
        Assert.Equal(
            "completed",
            Assert
                .Single(
                    listener.Measurements,
                    item => item.Name == GraphTelemetry.OperationsInstrumentName)
                .Tags
                .Single(tag => tag.Key == "graph.outcome")
                .Value);
    }
}
