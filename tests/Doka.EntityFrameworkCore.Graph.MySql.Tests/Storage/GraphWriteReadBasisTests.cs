namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises the productive current-source helper independently of writer and guard receipts.</summary>
public sealed partial class GraphWriteReadBasisTests
{
    private const string SharedName = "CurrentSource.Shared";
    private static readonly int[] s_expectedInt11 = [1, 1];
    private static readonly string[] s_expectedStringBeforeSecond = ["before", "second"];
    private static readonly long[] s_expectedLong11L = [11L];
    private static readonly long[] s_expectedLong22L = [22L];
    private static readonly string[] s_expectedStringBefore = ["before"];
    private static readonly CurrentScopeKey s_scope = new(1, 7);
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    public GraphWriteReadBasisTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }
}
