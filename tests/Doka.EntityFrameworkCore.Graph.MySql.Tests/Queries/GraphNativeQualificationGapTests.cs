namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises native principal, projected-host and pooled-filter qualification boundaries.</summary>
public sealed partial class GraphNativeQualificationGapTests
{
    private static readonly bool[] s_expectedBoolFalseTrueTrue = [false, true, true];

    private static readonly Guid s_start = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_goal = new("22222222-2222-2222-2222-222222222222");
    private static readonly Guid s_excluded = new("99999999-9999-9999-9999-999999999999");
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses isolated databases from the native assembly fixture.</summary>
    public GraphNativeQualificationGapTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }
}
