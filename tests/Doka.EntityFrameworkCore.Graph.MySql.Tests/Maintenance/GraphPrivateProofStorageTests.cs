namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks the native metadata authority used for installed private proof storage.</summary>
public sealed partial class GraphPrivateProofStorageTests
{
    private readonly GraphDatabaseFixture _servers;

    public GraphPrivateProofStorageTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }
}
