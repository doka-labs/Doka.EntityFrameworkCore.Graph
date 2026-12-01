namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Requires genuine input dictionary metadata and preserves unproved original comparison contexts.</summary>
public sealed partial class GraphNativeOwnerInputDomainTests
{
    // WHY: The static model callback that reads this probe is shared by every test in the process and receives no test
    // context; AsyncLocal scopes the probe to the current test's asynchronous flow.
    private static readonly AsyncLocal<EncodingCalls?> s_calls = new();
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphNativeOwnerInputDomainTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }
}
