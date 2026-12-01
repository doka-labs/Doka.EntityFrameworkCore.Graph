namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns bounded diagnostics at shared terminals without introducing database or export work.</summary>
internal static partial class GraphOperationDiagnostics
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
}
