namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Tests the native dictionary candidate without granting Graph input or row authority.</summary>
public sealed partial class GraphNativeLongUniqueDictionaryTests
{
    private static readonly string[] s_expectedString410042410062 = ["410042", "410062"];
    private static readonly string[] s_expectedStringRefEqRefRange = ["ref", "eq_ref", "range"];
    private static readonly string[] s_expectedStringSequenceInput = ["Sequence", "Input"];
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphNativeLongUniqueDictionaryTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }
}
