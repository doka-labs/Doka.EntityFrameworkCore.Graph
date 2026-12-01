namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Serializes listener-sensitive tests without changing production instrumentation.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class GraphTelemetryIsolation
{
    /// <summary>Gets the isolated listener test collection name.</summary>
    public const string Name = "Graph native telemetry";
}
