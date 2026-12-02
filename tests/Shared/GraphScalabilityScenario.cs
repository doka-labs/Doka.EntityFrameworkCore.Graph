namespace Doka.Graph.Testing;

/// <summary>Asserts public large-workload semantics independently of BDN measurements.</summary>
internal static class GraphScalabilityScenario
{
    /// <summary>Checks graph semantics independently of elapsed time and process-resource diagnostics.</summary>
    internal static void AssertOutcome(
        GraphScaleOutcome result,
        int edges
    ) => Assert.Null(GraphScaleExpectations.Mismatch(result, edges));
}
