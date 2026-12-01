namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks actual recursive, temporary and installed routes against independent literal expectations.</summary>
public sealed partial class GraphReachabilityBackendTests
{
    private const int WideLeaves = 192;
    private const long MergeNode = 500;
    private const long LastDeepNode = 564;

    private static readonly string[] s_expectedString15646656450015005646419999None =
        ["1->564:66", "564->500:1", "500->564:64", "1->9999:none"];

    private static readonly Pair<long>[] s_directed =
    [
        new(1, 4, true, false), new(4, 1, false, true), new(1, 6, false, false),
        new(6, 6, true, true), new(2, 5, true, false),
    ];

    private static readonly Pair<long>[] s_undirected =
    [
        new(3, 9, true, true), new(4, 9, true, true),
        new(8, 9, false, false), new(8, 8, true, true),
    ];

    private static readonly Guid s_joinedFirst = new("10000000-0000-0000-0000-000000000001");
    private static readonly Guid s_joinedMiddle = new("20000000-0000-0000-0000-000000000002");
    private static readonly Guid s_joinedLast = new("30000000-0000-0000-0000-000000000003");

    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    /// <summary>Uses the assembly-owned native database fixture without selecting another backend.</summary>
    /// <param name="fixture">The owner of isolated databases for selected MariaDB targets.</param>
    /// <param name="output">The diagnostic sink for actual parameterized native plans.</param>
    public GraphReachabilityBackendTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }
}
