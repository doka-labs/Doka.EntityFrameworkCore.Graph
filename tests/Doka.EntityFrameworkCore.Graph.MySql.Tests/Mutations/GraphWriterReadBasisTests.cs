namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Tests fixed flat read-basis controls before any productive writer strategy is qualified.</summary>
public sealed partial class GraphWriterReadBasisTests
{
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    /// <summary>Uses the existing isolated native servers and captures actual qualification evidence.</summary>
    public GraphWriterReadBasisTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }
}
