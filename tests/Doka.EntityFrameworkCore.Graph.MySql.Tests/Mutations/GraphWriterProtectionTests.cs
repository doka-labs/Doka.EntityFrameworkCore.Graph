namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies native writer protection without publishing a production mutation protocol.</summary>
public sealed partial class GraphWriterProtectionTests
{
    private static readonly string[] s_expectedStringGraphIdPublicId = ["GraphId", "PublicId"];
    private readonly ITestOutputHelper _output;

    private readonly GraphDatabaseFixture _servers;

    /// <summary>Uses the existing isolated database fixture and records literal native observations.</summary>
    public GraphWriterProtectionTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }
}
