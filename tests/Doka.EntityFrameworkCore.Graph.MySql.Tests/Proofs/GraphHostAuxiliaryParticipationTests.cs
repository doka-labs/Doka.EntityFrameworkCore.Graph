namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Requires ordinary auxiliary membership to include its actual scoped parent and proof header.</summary>
public sealed partial class GraphHostAuxiliaryParticipationTests
{
    private static readonly string[] s_expectedStringChildParent = ["child", "parent"];
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">Supplies isolated real native databases on each selected Testcontainers target.</param>
    public GraphHostAuxiliaryParticipationTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }
}
