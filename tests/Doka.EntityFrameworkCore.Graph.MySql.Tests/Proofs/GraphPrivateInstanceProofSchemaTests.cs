namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises generated proof-address DDL, independently of mutation permits or proof freshness.</summary>
public sealed partial class GraphPrivateInstanceProofSchemaTests
{
    private const int CompleteKeyLabelLength = 767;
    private static readonly string[] s_expectedStringU0001F600Z = ["\U0001F600", "z"];
    private static readonly string[] s_expectedStringZu0001F600 = ["z", "\U0001F600"];
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphPrivateInstanceProofSchemaTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }
}
