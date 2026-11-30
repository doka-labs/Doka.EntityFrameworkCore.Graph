namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns bounded diagnostics at shared terminals without introducing database or export work.</summary>
internal static class GraphOperationDiagnostics
{
    private static readonly ActivitySource s_source = new(GraphTelemetry.ActivitySourceName);
    private static readonly Meter s_meter = new(GraphTelemetry.MeterName);

    private static readonly Counter<long> s_operations =
        s_meter.CreateCounter<long>(
            GraphTelemetry.OperationsInstrumentName,
            "{operation}",
            "Completed logical graph executions, including failures and explicit partial results.");

    private static readonly Histogram<double> s_duration =
        s_meter.CreateHistogram<double>(
            GraphTelemetry.DurationInstrumentName,
            "s",
            "Logical execution lifetime, including result consumption and required cleanup.");

    private static readonly GraphExecutionMetrics s_executionMetrics = new(s_meter);

    // WHY: Nested public calls of one logical operation, such as atomic children and page counts, enter through their
    // own entry points; the ambient observation lets them reuse the outer owner instead of opening a second one.
    private static readonly AsyncLocal<GraphOperationObservation?> s_current = new();

    private static bool IsEnabled => s_source.HasListeners()
        || s_operations.Enabled
        || s_duration.Enabled
        || s_executionMetrics.IsEnabled;

    /// <summary>Executes the original terminal directly when no source has a listener.</summary>
    /// <remarks>Static callbacks and value states avoid request closures on the ordinary disabled path.</remarks>
    internal static Task<TResult> RunAsync<TState, TResult>(
        GraphTelemetryOperation operation,
        string? provider,
        TState state,
        Func<TState, CancellationToken, Task<TResult>> execute,
        Func<TResult, GraphStopReason>? stopReason,
        CancellationToken cancellationToken
    )
    {
        if (!IsEnabled
            || s_current.Value is { IsActive: true })
        {
            return execute(state, cancellationToken);
        }

        return RunObservedAsync(operation, provider, state, execute, stopReason, cancellationToken);
    }

    /// <summary>Preserves the original no-result Task when diagnostics is disabled or already owned.</summary>
    internal static Task RunAsync<TState>(
        GraphTelemetryOperation operation,
        string? provider,
        TState state,
        Func<TState, CancellationToken, Task> execute,
        CancellationToken cancellationToken
    )
    {
        if (!IsEnabled
            || s_current.Value is { IsActive: true })
        {
            return execute(state, cancellationToken);
        }

        return RunObservedAsync(operation, provider, state, execute, cancellationToken);
    }

    /// <summary>Starts an observation only inside the actual asynchronous execution context.</summary>
    internal static GraphOperationObservation? Begin(
        GraphTelemetryOperation operation,
        string? provider
    )
    {
        if (!IsEnabled
            || s_current.Value is { IsActive: true })
        {
            return null;
        }

        // WHY: One logical owner suppresses child commands and composed page/count/group work.
        // The AsyncLocal is touched only while a Host has explicitly requested diagnostics.
        var name = OperationName(operation);
        var previousActivity = Activity.Current;
        Activity? activity = null;

        try
        {
            // WHY: Retain ownership before Start invokes Host ActivityStarted callbacks. A
            // callback may throw after .NET has already made this Activity current.
            activity = s_source.CreateActivity(name, ActivityKind.Internal);
            activity?.Start();
        }
        catch (Exception)
        {
            StopActivity(activity, previousActivity);
            activity = null;
        }

        if (activity is null
            && !s_operations.Enabled
            && !s_duration.Enabled
            && !s_executionMetrics.IsEnabled)
        {
            return null;
        }

        var observation = new GraphOperationObservation(
            name,
            ProviderCategory(provider),
            activity,
            previousActivity);

        s_current.Value = observation;
        GraphExecutionObservationContext.Current = observation.ExecutionObservations;

        return observation;
    }

    /// <summary>Reads the already configured provider only when a Host requested diagnostics.</summary>
    internal static GraphOperationObservation? Begin(
        GraphTelemetryOperation operation,
        DbContext? context
    )
    {
        if (!IsEnabled
            || s_current.Value is { IsActive: true })
        {
            return null;
        }

        return Begin(operation, context?.Database.ProviderName);
    }

    /// <summary>Consumes facts at their completed boundary, never an older annotation on a reused error.</summary>
    internal static void RecordCompletedBoundary(
        Exception failure
    )
    {
        if (s_current.Value is { IsActive: true } observation)
        {
            observation.RecordBoundary(failure);
        }
    }

    private static void StopActivity(
        Activity? activity,
        Activity? previousActivity
    )
    {
        try
        {
            activity?.Dispose();
        }
        catch
        {
            // ignored
        }
        finally
        {
            // WHY: .NET invokes ActivityStopped before restoring Activity.Current. Even a
            // throwing Host listener must not leave the released graph Activity current.
            if (!ReferenceEquals(Activity.Current, previousActivity))
            {
                try
                {
                    Activity.Current = previousActivity;
                }
                catch
                {
                    // ignored
                }
            }
        }
    }

    private static async Task<TResult> RunObservedAsync<TState, TResult>(
        GraphTelemetryOperation operation,
        string? provider,
        TState state,
        Func<TState, CancellationToken, Task<TResult>> execute,
        Func<TResult, GraphStopReason>? stopReason,
        CancellationToken cancellationToken
    )
    {
        using var observation = Begin(operation, provider);

        try
        {
            var result = await execute(state, cancellationToken)
                .ConfigureAwait(false);

            observation?.Complete(null, stopReason?.Invoke(result) ?? GraphStopReason.Completed);

            return result;
        }
        catch (Exception failure)
        {
            observation?.Complete(failure);

            throw;
        }
    }

    private static async Task RunObservedAsync<TState>(
        GraphTelemetryOperation operation,
        string? provider,
        TState state,
        Func<TState, CancellationToken, Task> execute,
        CancellationToken cancellationToken
    )
    {
        using var observation = Begin(operation, provider);

        try
        {
            await execute(state, cancellationToken)
                .ConfigureAwait(false);

            observation?.Complete(null);
        }
        catch (Exception failure)
        {
            observation?.Complete(failure);

            throw;
        }
    }

    private static string ProviderCategory(
        string? provider
    ) => provider switch
    {
        "Doka.EntityFrameworkCore.MySql" => "mysql",
        "Npgsql.EntityFrameworkCore.PostgreSQL" => "postgresql",
        "Microsoft.EntityFrameworkCore.Sqlite" => "sqlite",
        "Microsoft.EntityFrameworkCore.SqlServer" => "sqlserver",
        _ => "unspecified",
    };

    private static string OperationName(
        GraphTelemetryOperation operation
    ) => operation switch
    {
        GraphTelemetryOperation.ContainsNode => "graph.query.contains_node",
        GraphTelemetryOperation.Reachability => "graph.query.reachability",
        GraphTelemetryOperation.Path => "graph.query.path",
        GraphTelemetryOperation.CostPath => "graph.query.cost_path",
        GraphTelemetryOperation.Journey => "graph.query.journey",
        GraphTelemetryOperation.SetList => "graph.query.list",
        GraphTelemetryOperation.SetAny => "graph.query.any",
        GraphTelemetryOperation.SetCount => "graph.query.count",
        GraphTelemetryOperation.SetPage => "graph.query.page",
        GraphTelemetryOperation.SetStream => "graph.query.stream",
        GraphTelemetryOperation.EdgeEnsure => "graph.mutation.edge_ensure",
        GraphTelemetryOperation.EdgeRemove => "graph.mutation.edge_remove",
        GraphTelemetryOperation.EdgeCreate => "graph.mutation.edge_create",
        GraphTelemetryOperation.EdgeExchange => "graph.mutation.edge_exchange",
        GraphTelemetryOperation.EdgeData => "graph.mutation.edge_data",
        GraphTelemetryOperation.EdgeCost => "graph.mutation.edge_cost",
        GraphTelemetryOperation.EdgeTemporal => "graph.mutation.edge_temporal",
        GraphTelemetryOperation.Bulk => "graph.mutation.bulk",
        GraphTelemetryOperation.Group => "graph.mutation.group",
        GraphTelemetryOperation.NodeLifecycle => "graph.mutation.node_lifecycle",
        GraphTelemetryOperation.NodeData => "graph.mutation.node_data",
        GraphTelemetryOperation.InstanceLifecycle => "graph.mutation.instance_lifecycle",
        GraphTelemetryOperation.Version => "graph.query.version",
        GraphTelemetryOperation.HostSave => "graph.mutation.host_save",
        GraphTelemetryOperation.MaintenanceValidate => "graph.maintenance.validate",
        GraphTelemetryOperation.MaintenancePlan => "graph.maintenance.plan",
        GraphTelemetryOperation.MaintenanceRebuild => "graph.maintenance.rebuild",
        GraphTelemetryOperation.MaintenanceOnline => "graph.maintenance.online_rebuild",
        GraphTelemetryOperation.MaintenanceOnlineInspect => "graph.maintenance.online_inspect",
        GraphTelemetryOperation.MaintenanceOnlineRecover => "graph.maintenance.online_recover",
        GraphTelemetryOperation.MaintenanceInitialize => "graph.maintenance.initialize",
        GraphTelemetryOperation.IndexRefresh => "graph.index.refresh",
        GraphTelemetryOperation.IndexOpen => "graph.index.open",
        GraphTelemetryOperation.IndexRetire => "graph.index.retire",
        GraphTelemetryOperation.IndexDrop => "graph.index.drop",
        GraphTelemetryOperation.IndexRead => "graph.index.read",
        GraphTelemetryOperation.IndexCount => "graph.index.count",
        GraphTelemetryOperation.IndexPage => "graph.index.page",
        _ => throw new ArgumentOutOfRangeException(nameof(operation)),
    };

    /// <summary>Retains only diagnostic categories and monotonic timing for one observed operation.</summary>
    internal sealed class GraphOperationObservation : IDisposable
    {
        private readonly Activity? _activity;
        private readonly string _operation;
        private readonly Activity? _previousActivity;
        private readonly string _provider;
        private readonly long _started = Stopwatch.GetTimestamp();
        private Exception? _boundaryFailure;
        private string? _budget;
        private bool _cleanupFailed;
        private bool _completed;
        private bool _disposed;
        private string _outcome = "incomplete";
        private string? _rollback;

        internal GraphOperationObservation(
            string operation,
            string provider,
            Activity? activity,
            Activity? previousActivity
        )
        {
            _operation = operation;
            _provider = provider;
            _activity = activity;
            _previousActivity = activity is null
                ? null
                : previousActivity;

            // WHY: Numeric ledgers are opt-in independently of tracing and operation timing.
            // Independent Core budget scopes share this fixed aggregate, not each other's limits.
            ExecutionObservations = s_executionMetrics.IsEnabled
                ? new GraphExecutionObservations(aggregateScopes: true)
                : null;

            try
            {
                _activity?.SetTag("graph.operation", operation);
                _activity?.SetTag("graph.provider", provider);
            }
            catch (Exception)
            {
                // WHY: Host listener failures must not change a graph result or replace native failures.
            }
        }

        internal bool IsActive => !Volatile.Read(ref _disposed);
        internal GraphExecutionObservations? ExecutionObservations { get; }

        /// <summary>Stops this logical lifetime once and releases its ambient ownership.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            Volatile.Write(ref _disposed, true);
            _boundaryFailure = null;

            if (ReferenceEquals(s_current.Value, this))
            {
                s_current.Value = null;
                GraphExecutionObservationContext.Current = null;
            }

            var tags = new TagList
            {
                { "graph.operation", _operation },
                { "graph.provider", _provider },
                { "graph.outcome", _outcome },
            };

            if (_budget is not null)
            {
                tags.Add("graph.budget", _budget);
            }

            if (_rollback is not null)
            {
                tags.Add("graph.rollback", _rollback);
                tags.Add("graph.cleanup_failed", _cleanupFailed);
            }

            s_executionMetrics.Complete(ExecutionObservations, tags);

            // WHY: Every observation is optional. Listener exceptions must not break another
            // listener's completion or alter the original database/cleanup outcome.
            try
            {
                s_operations.Add(1, tags);
            }
            catch
            {
                // ignored
            }

            try
            {
                s_duration.Record(
                    Stopwatch.GetElapsedTime(_started)
                        .TotalSeconds,
                    tags);
            }
            catch
            {
                // ignored
            }

            if (_activity is not null)
            {
                StopActivity(_activity, _previousActivity);
            }
        }

        /// <summary>Records the known result only after the operation's required cleanup has completed.</summary>
        internal void Complete(
            Exception? failure,
            GraphStopReason stopReason = GraphStopReason.Completed,
            bool earlyDisposal = false
        )
        {
            if (_completed)
            {
                return;
            }

            _completed = true;
            _outcome = failure switch
            {
                OperationCanceledException => "cancelled",
                GraphBudgetExceededException => "budget_exceeded",
                null when stopReason is not GraphStopReason.Completed => "partial",
                null when earlyDisposal => "disposed",
                null => "completed",
                _ => "failed",
            };

            _budget = failure is GraphBudgetExceededException budget
                ? BudgetCategory(budget.StopReason)
                : BudgetCategory(stopReason);

            if (!ReferenceEquals(failure, _boundaryFailure))
            {
                _rollback = null;
                _cleanupFailed = false;
            }

            // WHY: Match the current completed boundary by identity, but do not retain an exception
            // (and its possible Host payloads) in a completed diagnostic execution context.
            _boundaryFailure = null;

            try
            {
                _activity?.SetTag("graph.outcome", _outcome);

                if (_budget is not null)
                {
                    _activity?.SetTag("graph.budget", _budget);
                }

                if (_rollback is not null)
                {
                    _activity?.SetTag("graph.rollback", _rollback);
                    _activity?.SetTag("graph.cleanup_failed", _cleanupFailed);
                }

                _activity?.SetStatus(
                    failure is null
                        ? ActivityStatusCode.Ok
                        : ActivityStatusCode.Error);
            }
            catch
            {
                // WHY: Diagnostics never replaces the original execution or cleanup exception.
            }
        }

        internal void RecordBoundary(
            Exception failure
        )
        {
            if (GraphFailures.Inspect(failure) is not { } boundary)
            {
                return;
            }

            _boundaryFailure = failure;
            _rollback = boundary.Disposition switch
            {
                GraphRollbackDisposition.NoRollbackNeededHostUsable => "not_needed_host_usable",
                GraphRollbackDisposition.ScopeRolledBackHostUsable => "scope_rolled_back_host_usable",
                GraphRollbackDisposition.HostRollbackRequired => "host_rollback_required",
                GraphRollbackDisposition.HostAlreadyRolledBack => "host_already_rolled_back",
                _ => "unknown",
            };

            _cleanupFailed = boundary.CleanupFailures.Count != 0;
        }

        /// <summary>Rebinds an open stream's context for resumed native work without owning a new activity.</summary>
        internal Activation Activate() => new(this);

        private static string? BudgetCategory(
            GraphStopReason reason
        ) => reason switch
        {
            GraphStopReason.Completed => null,
            GraphStopReason.ElapsedTimeLimit => "elapsed_time",
            GraphStopReason.TransitionLimit => "transitions",
            GraphStopReason.RetainedStateLimit => "retained_states",
            _ => "unspecified",
        };

        internal readonly struct Activation : IDisposable
        {
            private readonly GraphOperationObservation? _previous;
            private readonly Activity? _previousActivity;
            private readonly bool _changed;
            private readonly bool _changedActivity;
            private readonly GraphExecutionObservations? _previousObservations;

            internal Activation(
                GraphOperationObservation observation
            )
            {
                _previous = s_current.Value;
                _previousObservations = GraphExecutionObservationContext.Current;
                _previousActivity = Activity.Current;
                _changed = observation.IsActive && !ReferenceEquals(_previous, observation);
                _changedActivity = observation is { IsActive: true, _activity: not null }
                    && !ReferenceEquals(_previousActivity, observation._activity);

                if (_changed)
                {
                    s_current.Value = observation;
                    GraphExecutionObservationContext.Current = observation.ExecutionObservations;
                }

                if (_changedActivity)
                {
                    Activity.Current = observation._activity;
                }
            }

            public void Dispose()
            {
                if (_changed)
                {
                    s_current.Value = _previous;
                    GraphExecutionObservationContext.Current = _previousObservations;
                }

                if (_changedActivity)
                {
                    Activity.Current = _previousActivity;
                }
            }
        }
    }
}
