namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks native path witnesses against literal originals and bounded physical-source continuation.</summary>
public sealed partial class GraphPathExecutionTests
{
    private const long FixtureGraphId = 7;

    private static readonly SimpleCase[] s_simpleCases =
    [
        new("directed", 1, 2, 1), new("directed", 2, 1, 1), new("directed", 2, 5, 3),
        new("directed", 4, 1, -1), new("directed", 4, 4, 0), new("directed", 6, 6, 0),
        new("undirected", 3, 9, 1), new("undirected", 9, 3, 1), new("undirected", 4, 9, 2),
        new("undirected", 4, 4, 0), new("undirected", 8, 8, 0), new("undirected", 8, 9, -1),
        new("mixed", 1, 2, 1), new("mixed", 2, 1, 1), new("mixed", 2, 5, 1),
        new("mixed", 5, 2, 1), new("mixed", 1, 5, 2), new("mixed", 3, 5, 4),
        new("mixed", 3, 3, 0), new("mixed", 1, 6, -1),
    ];

    private static readonly LiteralEdge[] s_undirected =
    [
        new(9, 3, EdgeKind.Undirected), new(3, 4, EdgeKind.Undirected), new(4, 4, EdgeKind.Undirected),
        new(4, 5, EdgeKind.Undirected), new(5, 9, EdgeKind.Undirected),
    ];

    private static readonly LiteralEdge[] s_mixed =
    [
        new(1, 2, EdgeKind.Directed), new(2, 1, EdgeKind.Directed), new(5, 2, EdgeKind.Undirected),
        new(5, 3, EdgeKind.Directed), new(3, 3, EdgeKind.Undirected), new(3, 4, EdgeKind.Undirected),
        new(4, 1, EdgeKind.Directed),
    ];

    private static readonly ParallelOriginal[] s_parallel =
    [
        new(new PathEdgeId(101), 1, 2), new(new PathEdgeId(102), 1, 2),
        new(new PathEdgeId(201), 2, 1), new(new PathEdgeId(301), 2, 3),
        new(new PathEdgeId(302), 2, 3), new(new PathEdgeId(401), 3, 3),
    ];

    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Creates tests using the assembly's explicitly selected native targets.</summary>
    /// <param name="fixture">The owner of each isolated native database.</param>
    public GraphPathExecutionTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }
}
