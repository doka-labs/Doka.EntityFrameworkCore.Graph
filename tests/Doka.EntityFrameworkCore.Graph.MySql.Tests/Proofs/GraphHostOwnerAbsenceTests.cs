namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Separates actual held owner-domain absence from proof baselines and Host-save permission.</summary>
public sealed partial class GraphHostOwnerAbsenceTests
{
    private static readonly long[] s_expectedLong70L = [70L];
    private static readonly long[] s_expectedLong0L = [0L];
    private static readonly long[] s_expectedLong70L80L = [70L, 80L];
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">Owns isolated databases on each selected native Testcontainers target.</param>
    public GraphHostOwnerAbsenceTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }
}
