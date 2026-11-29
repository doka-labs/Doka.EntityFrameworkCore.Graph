namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies the configured graph areas requested or inspected by validation.</summary>
[PublicAPI]
[Flags]
public enum GraphValidationAreas
{
    /// <summary>Checks configured node, endpoint, identity and direction invariants.</summary>
    Structure = 1,

    /// <summary>Checks applicable data, cost, availability and duration rules.</summary>
    ConfiguredValues = 2,

    /// <summary>Checks configured version and incarnation requirements.</summary>
    VersionProofs = 4,

    /// <summary>Checks the derived structures actually configured for the graph.</summary>
    ConfiguredDerivedStructures = 8,

    /// <summary>Requests all configured areas without enabling optional features.</summary>
    AllConfigured = Structure | ConfiguredValues | VersionProofs | ConfiguredDerivedStructures,
}

/// <summary>Controls validation coverage and the retained issue sample.</summary>
[PublicAPI]
public sealed record GraphValidationOptions
{
    /// <summary>Gets the configured areas to inspect.</summary>
    public GraphValidationAreas Areas { get; init; } = GraphValidationAreas.AllConfigured;

    /// <summary>Gets the maximum retained individual findings; omitted findings remain counted.</summary>
    /// <remarks>This display cap does not stop inspection or replace the Host's execution budgets.</remarks>
    public int MaximumFindings { get; init; } = 128;

    internal void Validate()
    {
        if (Areas == 0
            || (Areas & ~GraphValidationAreas.AllConfigured) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(Areas));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(MaximumFindings);
    }
}

/// <summary>Identifies whether a maintenance count is known and how accurately it was obtained.</summary>
[PublicAPI]
public enum GraphCountAccuracy
{
    /// <summary>No qualified count was determined.</summary>
    Unknown,

    /// <summary>The value is explicitly an estimate for the reported scope.</summary>
    Estimated,

    /// <summary>The value is exact for the reported observation.</summary>
    Exact,
}

/// <summary>Preserves an explicit unknown, estimated or exact nonnegative maintenance count.</summary>
[PublicAPI]
public sealed class GraphCount
{
    private GraphCount(
        GraphCountAccuracy accuracy,
        long? value
    )
    {
        Accuracy = accuracy;
        Value = value;
    }

    /// <summary>Gets the count's stated accuracy.</summary>
    public GraphCountAccuracy Accuracy { get; }

    /// <summary>Gets the nonnegative count, or null when no count was determined.</summary>
    public long? Value { get; }

    internal static GraphCount Unknown { get; } = new(GraphCountAccuracy.Unknown, null);

    internal static GraphCount Exact(
        long value
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);

        return new GraphCount(GraphCountAccuracy.Exact, value);
    }
}

/// <summary>Identifies the qualified consistency basis used by maintenance.</summary>
[PublicAPI]
public enum GraphMaintenanceReadBasis
{
    /// <summary>One suitable native statement supplied the described observation.</summary>
    SingleStatement,

    /// <summary>A compatible qualified Host read scope supplied the observation.</summary>
    QualifiedHostReadScope,

    /// <summary>A qualified protected Host write scope supplied the observation.</summary>
    QualifiedWriteScope,
}

/// <summary>Describes the observation used by a maintenance result without exporting a snapshot handle.</summary>
[PublicAPI]
public sealed class GraphMaintenanceObservation
{
    internal GraphMaintenanceObservation(
        GraphMaintenanceReadBasis kind,
        string description
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        Kind = kind;
        Description = description;
    }

    /// <summary>Gets the consistency basis actually used by the operation.</summary>
    public GraphMaintenanceReadBasis Kind { get; }

    /// <summary>Gets a payload-free explanation of the observation and its consistency conditions.</summary>
    public string Description { get; }
}

/// <summary>Identifies one stable validation issue category.</summary>
[PublicAPI]
public enum GraphValidationCode
{
    /// <summary>A required reference or endpoint violates the configured contract.</summary>
    ReferenceIntegrity,

    /// <summary>Logical edge identity, direction or simple-edge uniqueness is inconsistent.</summary>
    EdgeIdentity,

    /// <summary>A configured version or incarnation requirement is not satisfied.</summary>
    VersionProof,

    /// <summary>A configured derived relation differs from its authoritative source.</summary>
    DerivedState,

    /// <summary>A configured data, cost, availability or duration rule is violated.</summary>
    ConfiguredValues,

    /// <summary>A required Host or provider prerequisite prevents the described work.</summary>
    HostPrerequisite,
}

/// <summary>Identifies a reported issue using the graph's complete typed reference domain.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The canonical node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The logical edge-key type.</typeparam>
/// <remarks>A malformed row without a valid finer address is reported at instance scope.</remarks>
[PublicAPI]
public abstract record GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private GraphIssueTarget() { }

    /// <summary>Targets the complete graph instance.</summary>
    /// <param name="Reference">The bound instance reference.</param>
    [PublicAPI]
    public sealed record Instance(GraphReference<TGraphKey> Reference)
        : GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>;

    /// <summary>Targets one valid node address in the graph.</summary>
    /// <param name="Reference">The bound node reference.</param>
    [PublicAPI]
    public sealed record Node(NodeReference<TGraphKey, TNodeKey> Reference)
        : GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>;

    /// <summary>Targets one valid logical original-edge address.</summary>
    /// <param name="Reference">The bound original-edge reference.</param>
    [PublicAPI]
    public sealed record Edge(EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Reference)
        : GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>;
}

/// <summary>Describes one retained finding without exporting Host payloads or raw database values.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The canonical node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The logical edge-key type.</typeparam>
[PublicAPI]
public sealed class GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphValidationIssue(
        GraphValidationCode code,
        GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey> target,
        string message
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        Code = code;
        Target = target;
        Message = message;
    }

    /// <summary>Gets the stable machine-readable issue category.</summary>
    public GraphValidationCode Code { get; }

    /// <summary>Gets the complete typed issue address.</summary>
    public GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey> Target { get; }

    /// <summary>Gets a payload-free explanation of the violated rule.</summary>
    public string Message { get; }
}

/// <summary>Reports the number of findings within one category.</summary>
[PublicAPI]
public sealed class GraphValidationIssueCount
{
    internal GraphValidationIssueCount(
        GraphValidationCode code,
        GraphCount count
    )
    {
        ArgumentNullException.ThrowIfNull(count);
        Code = code;
        Count = count;
    }

    /// <summary>Gets the category being counted.</summary>
    public GraphValidationCode Code { get; }

    /// <summary>Gets the count and its explicit accuracy, including omitted individual findings.</summary>
    public GraphCount Count { get; }
}

/// <summary>Reports completed inspection of explicitly stated configured graph areas.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The canonical node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The logical edge-key type.</typeparam>
[PublicAPI]
public sealed class GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphValidationReport(
        GraphReference<TGraphKey> graph,
        GraphValidationAreas requested,
        GraphValidationAreas validated,
        GraphMaintenanceObservation observation,
        IReadOnlyList<GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>> findings,
        IReadOnlyList<GraphValidationIssueCount> counts,
        long total
    )
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(counts);
        ArgumentOutOfRangeException.ThrowIfNegative(total);
        graph.EnsureValid();

        if ((validated & ~requested) != 0
            || findings.Count > total)
        {
            throw new ArgumentException("A report must preserve its actual inspected scope and finding count.");
        }

        Graph = graph;
        RequestedAreas = requested;
        ValidatedAreas = validated;
        Observation = observation;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Findings = Array.AsReadOnly(findings.ToArray());

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        FindingCounts = Array.AsReadOnly(counts.ToArray());
        TotalFindingCount = GraphCount.Exact(total);
        IsValid = total == 0;
        FindingsTruncated = findings.Count < total;
    }

    /// <summary>Gets the complete graph instance inspected by this report.</summary>
    public GraphReference<TGraphKey> Graph { get; }

    /// <summary>Gets the areas requested by the caller.</summary>
    public GraphValidationAreas RequestedAreas { get; }

    /// <summary>Gets the configured areas whose stated checks actually completed.</summary>
    public GraphValidationAreas ValidatedAreas { get; }

    /// <summary>Gets the actual consistency basis of the inspection.</summary>
    public GraphMaintenanceObservation Observation { get; }

    /// <summary>Gets whether the completed checks found no violations.</summary>
    /// <remarks>This makes no claim about uninspected areas or a later database state.</remarks>
    public bool IsValid { get; }

    /// <summary>Gets the owned bounded sample of individual findings.</summary>
    public IReadOnlyList<GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>> Findings { get; }

    /// <summary>Gets category counts including findings outside the retained sample.</summary>
    public IReadOnlyList<GraphValidationIssueCount> FindingCounts { get; }

    /// <summary>Gets the total number of findings in this inspection.</summary>
    public GraphCount TotalFindingCount { get; }

    /// <summary>Gets whether additional findings were omitted from the individual sample.</summary>
    public bool FindingsTruncated { get; }
}

/// <summary>Identifies the explicitly requested rebuild procedure.</summary>
[PublicAPI]
public enum GraphRebuildMode
{
    /// <summary>Uses a qualified scope-specific write pause.</summary>
    WritePaused,

    /// <summary>Uses separately qualified capture, shadow-build, activation and recovery phases.</summary>
    Online,
}

/// <summary>Identifies the rebuild prerequisites established by a preview.</summary>
[PublicAPI]
public enum GraphRebuildReadiness
{
    /// <summary>The inspected prerequisites were satisfied at the preview's observation.</summary>
    Ready,

    /// <summary>Known findings prevent the requested rebuild.</summary>
    Blocked,

    /// <summary>The preview could not establish every required prerequisite.</summary>
    Undetermined,

    /// <summary>The graph has no configured derived rebuild target.</summary>
    NoConfiguredTargets,
}

/// <summary>Identifies a configured derived structure independently of executable SQL.</summary>
/// <param name="Name">The logical identity of the derived structure.</param>
[PublicAPI]
public sealed record GraphDerivedStructure(string Name);

/// <summary>Reports a non-executable rebuild preview for one observed graph state.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The canonical node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The logical edge-key type.</typeparam>
[PublicAPI]
public sealed class GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphRebuildPlan(
        GraphReference<TGraphKey> graph,
        GraphRebuildMode mode,
        GraphMaintenanceObservation observation,
        IReadOnlyList<GraphDerivedStructure> targets,
        GraphRebuildReadiness readiness,
        IReadOnlyList<GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>> blockers,
        long blockerCount,
        GraphCount nodeCount,
        GraphCount edgeCount,
        GraphCount derivedEntryCount
    )
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(blockers);
        ArgumentOutOfRangeException.ThrowIfNegative(blockerCount);
        graph.EnsureValid();

        if (blockers.Count > blockerCount)
        {
            throw new ArgumentException("The retained blocker sample cannot exceed its total count.");
        }

        Graph = graph;
        Mode = mode;
        Observation = observation;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Targets = Array.AsReadOnly(targets.ToArray());
        Readiness = readiness;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Blockers = Array.AsReadOnly(blockers.ToArray());
        TotalBlockerCount = GraphCount.Exact(blockerCount);
        BlockersTruncated = blockers.Count < blockerCount;
        NodeCount = nodeCount;
        EdgeCount = edgeCount;
        DerivedEntryCount = derivedEntryCount;
    }

    /// <summary>Gets the complete instance considered by the preview.</summary>
    public GraphReference<TGraphKey> Graph { get; }

    /// <summary>Gets the procedure requested for this preview.</summary>
    public GraphRebuildMode Mode { get; }

    /// <summary>Gets the observation used for this preview.</summary>
    public GraphMaintenanceObservation Observation { get; }

    /// <summary>Gets the configured derived targets considered by this preview.</summary>
    public IReadOnlyList<GraphDerivedStructure> Targets { get; }

    /// <summary>Gets the observed readiness without reserving a future execution state.</summary>
    public GraphRebuildReadiness Readiness { get; }

    /// <summary>Gets the owned bounded sample of findings blocking or qualifying the rebuild.</summary>
    public IReadOnlyList<GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>> Blockers { get; }

    /// <summary>Gets the blocker count including findings omitted from the sample.</summary>
    public GraphCount TotalBlockerCount { get; }

    /// <summary>Gets whether individual blockers were omitted from the sample.</summary>
    public bool BlockersTruncated { get; }

    /// <summary>Gets the reported authoritative node count and its accuracy.</summary>
    public GraphCount NodeCount { get; }

    /// <summary>Gets the reported logical original-edge count and its accuracy.</summary>
    public GraphCount EdgeCount { get; }

    /// <summary>Gets the reported derived target-entry count and its accuracy.</summary>
    public GraphCount DerivedEntryCount { get; }
}

/// <summary>Reports completed rebuild work without claiming the Host's outer commit.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
[PublicAPI]
public sealed class GraphRebuildReceipt<TGraphKey>
    where TGraphKey : notnull
{
    internal GraphRebuildReceipt(
        GraphReference<TGraphKey> graph,
        GraphRebuildMode mode,
        IReadOnlyList<GraphDerivedStructure> targets
    )
    {
        ArgumentNullException.ThrowIfNull(targets);
        graph.EnsureValid();
        Graph = graph;
        Mode = mode;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Targets = Array.AsReadOnly(targets.ToArray());
    }

    /// <summary>Gets the complete instance addressed by the completed work.</summary>
    public GraphReference<TGraphKey> Graph { get; }

    /// <summary>Gets the procedure actually used.</summary>
    public GraphRebuildMode Mode { get; }

    /// <summary>Gets the configured derived targets addressed by the operation.</summary>
    public IReadOnlyList<GraphDerivedStructure> Targets { get; }
}

/// <summary>Selects a maintenance operation for metadata-only capability inspection.</summary>
[PublicAPI]
public enum GraphMaintenanceOperation
{
    /// <summary>Inspects graph validity for the requested configured areas.</summary>
    Validate,

    /// <summary>Previews the default write-paused rebuild.</summary>
    PlanRebuild,

    /// <summary>Previews the separately qualified online rebuild.</summary>
    PlanOnlineRebuild,

    /// <summary>Executes the default write-paused rebuild.</summary>
    Rebuild,

    /// <summary>Explicitly initializes selected private proof owners for complete existing state.</summary>
    InitializePrivateProofs,

    /// <summary>Executes explicit Host capture, build, activation and cleanup phases.</summary>
    RebuildOnline,

    /// <summary>Reads current durable online recovery needs without modifying state.</summary>
    InspectOnlineRebuild,

    /// <summary>Explicitly aborts incomplete capture or cleans a committed replacement.</summary>
    RecoverOnlineRebuild,
}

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

public sealed partial class GraphScope<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Describes maintenance of the complete graph instance without changing traversal restrictions.</summary>
    /// <returns>An immutable maintenance facade borrowing the same rental and resolved Host budgets.</returns>
    public GraphMaintenance<TGraphKey, TNodeKey, TEdgeKey> Maintenance()
    {
        Binding.ValidateReferenceAddress();
        var restricted = _nodePredicates.Count != 0
            || _edgePredicates.Count != 0
            || _nodeDataPredicates.Count != 0
            || _edgeDataPredicates.Count != 0;

        return new GraphMaintenance<TGraphKey, TNodeKey, TEdgeKey>(
            new GraphMutationBinding<TGraphKey>(
                Binding,
                _identity,
                _options,
                _explicitStructural,
                restricted));
    }

    /// <summary>Validates the configured areas through the same complete maintenance facade.</summary>
    /// <param name="cancellationToken">The token controlling qualified inspection.</param>
    /// <returns>The facade's explicit-scope validation report.</returns>
    public Task<GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>> ValidateAsync(
        CancellationToken cancellationToken
    ) => Maintenance()
        .ValidateAsync(cancellationToken);

    /// <summary>Previews the default rebuild through the same complete maintenance facade.</summary>
    /// <param name="cancellationToken">The token controlling preview work.</param>
    /// <returns>A non-executable rebuild preview.</returns>
    public Task<GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>> PlanRebuildAsync(
        CancellationToken cancellationToken
    ) => Maintenance()
        .PlanRebuildAsync(cancellationToken);

    /// <summary>Rebuilds configured derived state through the same maintenance facade.</summary>
    /// <param name="cancellationToken">The token controlling forward work.</param>
    /// <returns>The completed work receipt without an outer-commit claim.</returns>
    public Task<GraphRebuildReceipt<TGraphKey>> RebuildAsync(
        CancellationToken cancellationToken
    ) => Maintenance()
        .RebuildAsync(cancellationToken);
}

/// <summary>Shares the actual native mutation registration with the separate maintenance responsibilities.</summary>
internal interface IGraphAdjacencyMaintenanceExecutor
{
    GraphSupport InspectMaintenanceSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphMaintenanceOperation operation
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    Task<GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>> ValidateAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphValidationOptions options,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    Task<GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>> PlanRebuildAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphRebuildMode mode,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    Task<GraphRebuildReceipt<TGraphKey>> RebuildAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;
}
