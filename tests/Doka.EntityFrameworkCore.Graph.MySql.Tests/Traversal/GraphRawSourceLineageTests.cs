namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Separates observed physical row lineage from an independently injective graph identity.</summary>
public sealed partial class GraphRawSourceLineageTests
{
    // WHY: The static model callback that reads this probe is shared by every test in the process and receives no test
    // context; AsyncLocal scopes the probe to the current test's asynchronous flow.
    private static readonly AsyncLocal<NullReadState?> s_nullReads = new();
    private readonly GraphDatabaseFixture _servers;

    public GraphRawSourceLineageTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }
}
