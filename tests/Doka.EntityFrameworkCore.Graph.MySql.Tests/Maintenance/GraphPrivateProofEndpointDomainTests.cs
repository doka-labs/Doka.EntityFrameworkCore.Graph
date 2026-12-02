namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Observes accepted direct endpoint domains without treating read equality as write capacity.</summary>
public sealed partial class GraphPrivateProofEndpointDomainTests
{
    private readonly GraphDatabaseFixture _servers;

    public GraphPrivateProofEndpointDomainTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }
}
