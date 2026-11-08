using System.Diagnostics.Metrics;

namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Verifies listener-selected numeric observations at real public execution boundaries.</summary>
[Collection(GraphTelemetryIsolation.Name)]
public sealed class GraphTelemetryExecutionTests
{
    /// <summary>A public path consumes the numeric owner ledger after its native readers have closed.</summary>
    [Fact]
    public async Task PublicPathPublishesNumericWorkAndReleasedOwnership()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphTelemetryDatabase.CreateAsync(cancellationToken);
        await using var transaction = await database.Context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        using var listener = new GraphTelemetryProbe();

        // Act
        var result = await database
            .Scope
            .PathsBetween(1, 2)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        Assert.Contains(
            listener.Measurements,
            item => item is { Name: "doka.graph.execution.work", Value: > 0 });

        Assert.Contains(
            listener.Measurements,
            item => item.Name == "doka.graph.execution.ownership"
                && item.Tags.Any(
                    // WHY: Equals retains object dispatch for tag values; a constant pattern restricts their type.
                    // ReSharper disable once MergeIntoPattern
                    tag => tag.Key is "graph.measure" && Equals(tag.Value, "peak"))
                && item.Value > 0);

        Assert.Contains(
            listener.Measurements,
            item => item.Name == "doka.graph.execution.ownership"
                && item.Tags.Any(
                    // WHY: Equals retains object dispatch for tag values; a constant pattern restricts their type.
                    // ReSharper disable once MergeIntoPattern
                    tag => tag.Key is "graph.measure" && Equals(tag.Value, "retained"))
                && item.Value == 0);

        Assert.Single(listener.Activities);
        Assert.Single(listener.Measurements, item => item.Name == GraphTelemetry.OperationsInstrumentName);
        Assert.Same(transaction, database.Context.Database.CurrentTransaction);
        Assert.DoesNotContain(
            "private-",
            string.Join(
                " ",
                listener
                    .Measurements
                    .SelectMany(item => item.Tags)
                    .Select(tag => tag.Value)));
    }

    /// <summary>Unobserved work retains only the existing optional budget counters.</summary>
    [Fact]
    public void DisabledExecutionHasNoObservationLedger()
    {
        // Arrange
        var options = new GraphQueryOptions();

        // Act
        var execution = new GraphExecutionScope(
            options,
            timeProvider: default,
            observations: default,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(execution.Observations);
    }

    /// <summary>Trace sampling alone does not request the detailed numeric work collector.</summary>
    [Fact]
    public async Task TraceOnlyExecutionHasNoObservationLedger()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe(metrics: false);

        // Act
        var observations = await GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Path,
            "Microsoft.EntityFrameworkCore.Sqlite",
            new GraphQueryOptions(),
            static (options, operationCancellationToken) =>
                Task.FromResult(
                    new GraphExecutionScope(
                        options,
                        timeProvider: default,
                        observations: default,
                        cancellationToken: operationCancellationToken).Observations),
            null,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(observations);
        Assert.Single(listener.Activities);
    }

    /// <summary>Independent budgets contribute one simultaneous ownership ledger without false reuse errors.</summary>
    [Fact]
    public async Task NestedScopesPreserveIndependentLimitsAndOneAggregatePeak()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();

        // Act
        var ledger = await GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Group,
            "Microsoft.EntityFrameworkCore.Sqlite",
            0,
            static (_, operationCancellationToken) =>
            {
                var first = new GraphExecutionScope(
                    new GraphQueryOptions { MaxRetainedSearchStates = 3 },
                    timeProvider: default,
                    observations: default,
                    cancellationToken: operationCancellationToken);

                var second = new GraphExecutionScope(
                    new GraphQueryOptions { MaxRetainedSearchStates = 4 },
                    timeProvider: default,
                    observations: default,
                    cancellationToken: operationCancellationToken);

                first.Retain(3, GraphRetainedRole.LabelPayload);
                second.Retain(2, GraphRetainedRole.ProjectionRow);
                first.Release(3, GraphRetainedRole.LabelPayload);
                second.Retain(2, GraphRetainedRole.ProjectionRow);
                second.Release(4, GraphRetainedRole.ProjectionRow);

                return Task.FromResult(first.Observations);
            },
            null,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(ledger);
        Assert.False(ledger.IsOpen);
        var snapshot = ledger.Capture();
        Assert.True(snapshot.IsValid, snapshot.Invalidity.ToString());
        Assert.Equal(2, snapshot.ScopeCount);
        Assert.Equal(5, snapshot.ObservedPeak);
        Assert.Equal(7, snapshot.Acquired);
        Assert.Equal(7, snapshot.Released);
        Assert.Equal(0, snapshot.ObservedRetained);
        Assert.Equal(
            2,
            Assert.Single(
                    listener.Measurements,
                    item => item.Name == GraphTelemetry.ExecutionScopesInstrumentName)
                .Value);

        Assert.Single(listener.Activities);
    }

    /// <summary>Captured execution contexts cannot attach new work or late events to a completed ledger.</summary>
    [Fact]
    public async Task CompletedLedgerRejectsStaleContextsAndLateWork()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();

        // Act
        var captured = await GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Path,
            "Microsoft.EntityFrameworkCore.Sqlite",
            0,
            static (_, operationCancellationToken) =>
            {
                var execution = new GraphExecutionScope(
                    new GraphQueryOptions(),
                    timeProvider: default,
                    observations: default,
                    cancellationToken: operationCancellationToken);

                execution.AcquireTransition();

                return Task.FromResult((Context: ExecutionContext.Capture()!, Ledger: execution.Observations!));
            },
            null,
            TestContext.Current.CancellationToken);

        captured.Ledger.RecordWork(GraphObservationMetric.ExaminedTransitions, 100);
        captured.Ledger.Invalidate(GraphObservationInvalidity.CollectorReused);
        var stale = captured.Ledger;
        ExecutionContext.Run(
            captured.Context,
            _ =>
                stale = new GraphExecutionScope(
                    new GraphQueryOptions(),
                    timeProvider: default,
                    observations: default,
                    cancellationToken: TestContext.Current.CancellationToken).Observations,
            null);

        // Assert
        Assert.Null(stale);
        var snapshot = captured.Ledger.Capture();
        Assert.True(snapshot.IsValid, snapshot.Invalidity.ToString());
        Assert.Equal(1, snapshot.ScopeCount);
        Assert.Equal(1, snapshot.Work(GraphObservationMetric.ExaminedTransitions));
        Assert.Equal(
            1,
            listener.Measurements.Count(item =>
                item.Name == GraphTelemetry.ExecutionWorkInstrumentName));
    }

    /// <summary>Numeric subscriber failures cannot replace the graph failure or stop operation completion.</summary>
    [Fact]
    public async Task ThrowingNumericListenerPreservesTheOriginalGraphFailure()
    {
        // Arrange
        using var listener = new GraphTelemetryProbe();
        using var throwing = new MeterListener();
        throwing.InstrumentPublished = static (instrument, meter) =>
        {
            if (instrument.Meter.Name == GraphTelemetry.MeterName
                && instrument.Name == GraphTelemetry.ExecutionWorkInstrumentName)
            {
                meter.EnableMeasurementEvents(instrument);
            }
        };

        throwing.SetMeasurementEventCallback<long>(static (_, _, _, _) =>
            throw new InvalidOperationException("private listener payload"));

        throwing.Start();
        var original = new InvalidOperationException("private graph failure payload");

        // Act
        var failure = await Record.ExceptionAsync(() => GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Path,
            "Microsoft.EntityFrameworkCore.Sqlite",
            original,
            static (error, operationCancellationToken) =>
            {
                new GraphExecutionScope(
                    new GraphQueryOptions(),
                    timeProvider: default,
                    observations: default,
                    cancellationToken: operationCancellationToken).AcquireTransition();

                return Task.FromException<bool>(error);
            },
            null,
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(original, failure);
        Assert.Equal(
            "failed",
            Assert
                .Single(listener.Activities)
                .GetTagItem("graph.outcome"));

        Assert.Single(listener.Measurements, item => item.Name == GraphTelemetry.OperationsInstrumentName);
        Assert.Contains(listener.Measurements, item => item.Name == GraphTelemetry.ExecutionOwnershipInstrumentName);
    }
}
