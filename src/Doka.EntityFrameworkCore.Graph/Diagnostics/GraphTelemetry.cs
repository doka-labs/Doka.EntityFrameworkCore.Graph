namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies Graph's optional native tracing and metrics sources for Host-owned collection.</summary>
/// <remarks>
/// Graph installs no listener or exporter. Recorded dimensions contain fixed operation, provider,
/// outcome and budget categories; graph identities, mapped names, SQL and payloads are never added.
/// </remarks>
[PublicAPI]
public static class GraphTelemetry
{
    /// <summary>Gets the ActivitySource name used for actual logical graph executions.</summary>
    public const string ActivitySourceName = "Doka.EntityFrameworkCore.Graph";

    /// <summary>Gets the Meter name used for actual logical graph executions.</summary>
    public const string MeterName = "Doka.EntityFrameworkCore.Graph";

    /// <summary>Gets the counter of completed logical executions, classified by their actual outcome.</summary>
    public const string OperationsInstrumentName = "doka.graph.operations";

    /// <summary>Gets the histogram of complete execution lifetimes, in seconds.</summary>
    public const string DurationInstrumentName = "doka.graph.operation.duration";

    /// <summary>Gets the count of root execution scopes contributing to one logical diagnostic ledger.</summary>
    public const string ExecutionScopesInstrumentName = "doka.graph.execution.scopes";

    /// <summary>Gets completed mechanical work counts classified by a fixed work category.</summary>
    public const string ExecutionWorkInstrumentName = "doka.graph.execution.work";

    /// <summary>Gets logical record ownership, including simultaneous aggregate peak and final retention.</summary>
    /// <remarks>These measurements are record counts, not heap sizes or a sum of separate scope maxima.</remarks>
    public const string ExecutionOwnershipInstrumentName = "doka.graph.execution.ownership";

    /// <summary>Gets backing-slot capacity observations of graph-owned buffers, not process memory bytes.</summary>
    public const string ExecutionCapacityInstrumentName = "doka.graph.execution.capacity";

    /// <summary>Gets exact-number encoding observations, not deduplicated backing-array sizes.</summary>
    public const string ExecutionMagnitudeInstrumentName = "doka.graph.execution.magnitude";
}
