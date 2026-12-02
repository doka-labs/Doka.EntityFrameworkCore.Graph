namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks native structural isolation from mapped temporal rows and raw calendar preparation.</summary>
public sealed partial class GraphTemporalStructuralIsolationTests
{
    private const long FixtureGraphId = 7;

    private static readonly string[] s_expectedStringIsolationEdgesIsolationGraphsIsolationNodes =
        ["IsolationEdges", "IsolationGraphs", "IsolationNodes"];

    // WHY: The model's time converter and calendar reader are static callbacks without a test parameter; AsyncLocal
    // scopes their call counts to the running test's asynchronous flow.
    private static readonly AsyncLocal<ActivationObservation?> s_activation = new();
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses the assembly's owned native databases and command observations.</summary>
    /// <param name="fixture">The native database owner.</param>
    public GraphTemporalStructuralIsolationTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }
}
