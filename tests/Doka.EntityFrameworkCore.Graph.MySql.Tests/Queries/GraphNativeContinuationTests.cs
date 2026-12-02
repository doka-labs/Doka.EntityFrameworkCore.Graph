namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks physical native continuation independently of logical node or edge ordering.</summary>
public sealed partial class GraphNativeContinuationTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    /// <summary>Uses only assembly-owned databases and records diagnostic plans without timing gates.</summary>
    public GraphNativeContinuationTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }
}
