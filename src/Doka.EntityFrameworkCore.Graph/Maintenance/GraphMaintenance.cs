namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes explicit maintenance borrowing one complete graph-instance binding.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The canonical node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The logical edge-key type.</typeparam>
public sealed partial class GraphMaintenance<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphMaintenance(
        GraphMutationBinding<TGraphKey> binding
    )
    {
        Binding = binding;
    }

    internal GraphMutationBinding<TGraphKey> Binding { get; }

    /// <summary>Validates configured graph areas using a bounded default issue sample.</summary>
    /// <param name="cancellationToken">The token controlling qualified inspection.</param>
    /// <returns>A report limited to its explicitly stated inspected scope and observation.</returns>
    public Task<GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>> ValidateAsync(
        CancellationToken cancellationToken
    ) => ValidateAsync(new GraphValidationOptions(), cancellationToken);

    /// <summary>Validates requested configured areas and retains the requested bounded issue sample.</summary>
    /// <param name="options">The requested coverage and retained sample size.</param>
    /// <param name="cancellationToken">The token controlling qualified inspection.</param>
    /// <returns>A completed inspection report, never a success report for a canceled or failed query.</returns>
    public Task<GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>> ValidateAsync(
        GraphValidationOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        var executor = Prepare(GraphMaintenanceOperation.Validate, cancellationToken);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.MaintenanceValidate,
            Binding.Descriptor.ProviderName,
            (Executor: executor, Binding, Options: options),
            static (state, operationCancellationToken) =>
                state.Executor.ValidateAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    state.Binding,
                    state.Options,
                    operationCancellationToken),
            null,
            cancellationToken);
    }

    /// <summary>Previews the write-paused rebuild without reserving or changing graph state.</summary>
    /// <param name="cancellationToken">The token controlling the preview.</param>
    /// <returns>A non-executable preview with explicit scope, blockers and count accuracy.</returns>
    public Task<GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>> PlanRebuildAsync(
        CancellationToken cancellationToken
    ) => PlanRebuildAsync(
        GraphRebuildMode.WritePaused,
        cancellationToken);

    /// <summary>Previews the explicitly selected qualified rebuild procedure.</summary>
    /// <param name="mode">The write-paused or online procedure to inspect.</param>
    /// <param name="cancellationToken">The token controlling preview work.</param>
    /// <returns>A preview that is never an execution permit or reserved snapshot.</returns>
    public Task<GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>> PlanRebuildAsync(
        GraphRebuildMode mode,
        CancellationToken cancellationToken
    )
    {
        if (mode is not (GraphRebuildMode.WritePaused or GraphRebuildMode.Online))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        var executor = Prepare(
            mode is GraphRebuildMode.Online
                ? GraphMaintenanceOperation.PlanOnlineRebuild
                : GraphMaintenanceOperation.PlanRebuild,
            cancellationToken);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.MaintenancePlan,
            Binding.Descriptor.ProviderName,
            (Executor: executor, Binding, Mode: mode),
            static (state, operationCancellationToken) =>
                state.Executor.PlanRebuildAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    state.Binding,
                    state.Mode,
                    operationCancellationToken),
            null,
            cancellationToken);
    }

    /// <summary>Rebuilds configured derived state under the qualified scope-specific write pause.</summary>
    /// <param name="cancellationToken">Cancels forward work without removing mandatory cleanup.</param>
    /// <returns>The completed work receipt; the Host still owns its outer transaction.</returns>
    /// <remarks>Execution rechecks its prerequisites and does not consume an earlier preview as authority.</remarks>
    public Task<GraphRebuildReceipt<TGraphKey>> RebuildAsync(
        CancellationToken cancellationToken
    )
    {
        var executor = Prepare(GraphMaintenanceOperation.Rebuild, cancellationToken);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.MaintenanceRebuild,
            Binding.Descriptor.ProviderName,
            (Executor: executor, Binding),
            static (state, operationCancellationToken) =>
                state.Executor.RebuildAsync<TGraphKey, TNodeKey, TEdgeKey>(state.Binding, operationCancellationToken),
            null,
            cancellationToken);
    }

    /// <summary>Inspects declared maintenance support without opening a connection or reserving graph state.</summary>
    /// <param name="operation">The exact maintenance operation to inspect.</param>
    /// <returns>The actual native route's metadata qualification.</returns>
    public GraphSupport InspectSupport(
        GraphMaintenanceOperation operation
    )
    {
        ValidateOperation(operation);
        Binding.Validate();
        var executor = Binding.FindExecutor();

        return operation switch
        {
            GraphMaintenanceOperation.RebuildOnline
                or GraphMaintenanceOperation.InspectOnlineRebuild
                or GraphMaintenanceOperation.RecoverOnlineRebuild => executor is IGraphOnlineRebuildExecutor online
                    ? online.InspectOnlineRebuildSupport<TGraphKey, TNodeKey, TEdgeKey>(Binding)
                    : new GraphSupport(
                        GraphSupportStatus.Unsupported,
                        [new GraphSupportRequirement("OnlineRebuildExecutorRequired")]),
            GraphMaintenanceOperation.InitializePrivateProofs =>
                executor is IGraphPrivateProofInitializationExecutor initialization
                    ? initialization.InspectPrivateProofInitializationSupport<TGraphKey, TNodeKey, TEdgeKey>(Binding)
                    : new GraphSupport(
                        GraphSupportStatus.Unsupported,
                        [new GraphSupportRequirement("PrivateProofInitializationExecutorRequired")]),
            _ => executor is IGraphAdjacencyMaintenanceExecutor maintenance
                ? maintenance.InspectMaintenanceSupport<TGraphKey, TNodeKey, TEdgeKey>(Binding, operation)
                : new GraphSupport(
                    GraphSupportStatus.Unsupported,
                    [new GraphSupportRequirement("MaintenanceExecutorRequired")]),
        };
    }

    private IGraphAdjacencyMaintenanceExecutor Prepare(
        GraphMaintenanceOperation operation,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        Binding.HostBinding.ValidateReferenceAddress();
        var executor = Binding.ResolveExecutor() as IGraphAdjacencyMaintenanceExecutor
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.MissingExecutor,
                "The selected native executor does not provide the requested graph maintenance operation.");

        GraphQueryQualification.EnsureExecutable(
            executor.InspectMaintenanceSupport<TGraphKey, TNodeKey, TEdgeKey>(Binding, operation));

        return executor;
    }

    private static void ValidateOperation(
        GraphMaintenanceOperation operation
    )
    {
        if (operation is not (GraphMaintenanceOperation.Validate
            or GraphMaintenanceOperation.PlanRebuild
            or GraphMaintenanceOperation.PlanOnlineRebuild
            or GraphMaintenanceOperation.Rebuild
            or GraphMaintenanceOperation.InitializePrivateProofs
            or GraphMaintenanceOperation.RebuildOnline
            or GraphMaintenanceOperation.InspectOnlineRebuild
            or GraphMaintenanceOperation.RecoverOnlineRebuild))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }
    }
}
