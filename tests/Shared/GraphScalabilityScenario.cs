namespace Doka.Graph.Testing;

/// <summary>Groups graph workloads without serializing unrelated, isolated databases.</summary>
[CollectionDefinition(Name)]
public sealed class GraphScalabilityIsolation
{
    /// <summary>Names the collection independently inside each native test assembly.</summary>
    public const string Name = "Graph scalability diagnostics";
}

/// <summary>Asserts public large-workload semantics independently of BDN measurements.</summary>
internal static class GraphScalabilityScenario
{
    /// <summary>Checks graph semantics independently of elapsed time and process-resource diagnostics.</summary>
    internal static void AssertOutcome(
        GraphScaleOutcome result,
        int edges
    ) =>
        Assert.Null(GraphScaleExpectations.Mismatch(result, edges));
}
