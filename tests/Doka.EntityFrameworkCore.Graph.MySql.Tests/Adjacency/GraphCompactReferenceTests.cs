namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies native compact allocation independently of the later original-edge store.</summary>
public sealed partial class GraphCompactReferenceTests
{
    private const string FirstName = "r\u00e9sum\u00e9 ";
    private const string IsolateName = "isolate";
    private static readonly string s_originalName = "e" + (char)0x0301 + "dge ";
    private static readonly ScopeKey s_scope = new(2, 11, 7);
    private static readonly Guid s_first = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_isolate = new("22222222-2222-2222-2222-222222222222");
    private static readonly Guid s_original = new("dddddddd-dddd-dddd-dddd-dddddddddddd");
    private readonly GraphDatabaseFixture _servers;

    public GraphCompactReferenceTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }
}
