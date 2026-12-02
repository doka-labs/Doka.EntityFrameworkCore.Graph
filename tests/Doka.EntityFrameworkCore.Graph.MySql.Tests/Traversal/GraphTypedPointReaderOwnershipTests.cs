namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises authoritative typed reads with actual native data and independent Host cleanup owners.</summary>
public sealed partial class GraphTypedPointReaderOwnershipTests
{
    private static readonly long[] s_expectedLong11L = [11L];
    private static readonly int[] s_expectedInt1 = [1];

    // WHY: The static model callback that reads this probe is shared by every test in the process and receives no test
    // context; AsyncLocal scopes the probe to the current test's asynchronous flow.
    private static readonly AsyncLocal<ReaderFault?> s_bodyFault = new();
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    public GraphTypedPointReaderOwnershipTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }
}
