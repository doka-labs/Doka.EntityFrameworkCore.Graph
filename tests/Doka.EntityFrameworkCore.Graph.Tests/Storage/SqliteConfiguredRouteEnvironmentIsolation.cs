namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Serializes tests that temporarily change process-wide path resolution inputs.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SqliteConfiguredRouteEnvironmentIsolation
{
    /// <summary>Names the process-environment isolation boundary.</summary>
    public const string Name = "SQLite configured route environment";
}
