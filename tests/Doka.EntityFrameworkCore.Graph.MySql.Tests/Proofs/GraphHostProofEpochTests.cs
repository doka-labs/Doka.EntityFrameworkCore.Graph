namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises native lifecycle observations without claiming proof freshness or save permission.</summary>
public sealed partial class GraphHostProofEpochTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphHostProofEpochTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }
}
