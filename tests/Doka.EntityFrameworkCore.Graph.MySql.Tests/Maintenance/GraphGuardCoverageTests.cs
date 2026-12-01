namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>
/// Uses real corrupted derived relations and native publication interference as maintenance counterexamples.
/// </summary>
public sealed partial class GraphGuardCoverageTests
{
    private static readonly long[] s_expectedLong1L = [1L];
    private static readonly long[] s_expectedLong11L = [11L];
    private static readonly long[] s_expectedLong10L20L20L30L = [10L, 20L, 20L, 30L];
    private static readonly bool[] s_expectedBoolTrueTrueFalseTrue = [true, true, false, true];
    private static readonly long[] s_expectedLong10L = [10L];
    private static readonly long[] s_expectedLong20L = [20L];
    private static readonly long[] s_expectedLong10L20L30L = [10L, 20L, 30L];
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    public GraphGuardCoverageTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }
}
