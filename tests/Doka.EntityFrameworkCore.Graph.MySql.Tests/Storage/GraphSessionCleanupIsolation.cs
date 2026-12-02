namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Isolates the synthetic native-exception constructor's shared counter from other tests.</summary>

// WHY: The reflected constructor has process-wide state, unlike the independently owned test databases.
[CollectionDefinition("Native session cleanup constructor state", DisableParallelization = true)]
public sealed class GraphSessionCleanupIsolation;
