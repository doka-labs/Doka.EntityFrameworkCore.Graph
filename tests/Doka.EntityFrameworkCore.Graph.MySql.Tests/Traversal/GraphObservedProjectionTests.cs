namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Compares observed-carrier operands with actual ordinary EF scalar and navigation queries.</summary>
public sealed partial class GraphObservedProjectionTests
{
    private static readonly long[] s_expectedLong301L302L = [301L, 302L];
    private static readonly long[] s_expectedLong0L0L0L = [0L, 0L, 0L];
    private static readonly long[] s_expectedLong11L11L12L = [11L, 11L, 12L];
    private static readonly long[] s_expectedLong1011L = [1011L];
    private readonly GraphDatabaseFixture _fixture;

    public GraphObservedProjectionTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }
}
