namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks actual derived DML against native relationships and independent stored-row oracles.</summary>
public sealed partial class GraphAdjacencySchemaTests
{
    private const string FirstName = "r\u00e9sum\u00e9 ";
    private const string SecondName = "second";
    private static readonly string s_originalName = "e" + (char)0x0301 + "dge ";
    private static readonly ScopeKey s_scope = new(2, 11, 7);
    private static readonly Guid s_first = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_second = new("22222222-2222-2222-2222-222222222222");
    private static readonly Guid s_isolate = new("33333333-3333-3333-3333-333333333333");
    private static readonly Guid s_original = new("dddddddd-dddd-dddd-dddd-dddddddddddd");
    private readonly GraphDatabaseFixture _servers;

    public GraphAdjacencySchemaTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }
}
