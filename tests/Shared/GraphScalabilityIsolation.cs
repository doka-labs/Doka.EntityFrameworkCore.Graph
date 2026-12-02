namespace Doka.Graph.Testing;

/// <summary>Groups graph workloads without serializing unrelated, isolated databases.</summary>
[CollectionDefinition(Name)]
public sealed class GraphScalabilityIsolation
{
    /// <summary>Names the collection independently inside each native test assembly.</summary>
    public const string Name = "Graph scalability diagnostics";
}
