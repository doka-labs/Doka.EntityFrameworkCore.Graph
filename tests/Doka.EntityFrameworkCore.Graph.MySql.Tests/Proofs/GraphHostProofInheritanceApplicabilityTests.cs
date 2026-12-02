namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Separates inherited TPH rows from genuine aliases sharing one physical row.</summary>
public sealed partial class GraphHostProofInheritanceApplicabilityTests
{
    private const string Discriminator = "RowKind";
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">Owns the isolated native databases and selected Testcontainers profiles.</param>
    public GraphHostProofInheritanceApplicabilityTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }
}
