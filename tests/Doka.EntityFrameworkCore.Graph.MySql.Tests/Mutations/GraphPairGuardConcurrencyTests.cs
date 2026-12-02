namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Exercises real scoped current/range protection independently of the later original-edge writer.</summary>
public sealed partial class GraphPairGuardConcurrencyTests
{
    private const string FirstName = "r\u00e9sum\u00e9 ";
    private const string SecondName = "target";
    private static readonly string[] s_expectedStringGraphTenantStorageId = ["Graph", "Tenant", "StorageId"];
    private static readonly ulong[] s_expectedUlong1Ul2Ul3Ul = [1UL, 2UL, 3UL];

    private static readonly string[] s_expectedStringGraphTenantFromStorageId =
        ["Graph", "Tenant", "FromStorageId"];

    private static readonly GuardScopeKey s_scope = new(4, 1, 7);
    private static readonly string[] s_layoutNames = ["none", "native", "nodes", "originals", "both"];
    private static readonly Guid s_firstNode = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_secondNode = new("22222222-2222-2222-2222-222222222222");
    private static readonly Guid s_originalId = new("dddddddd-dddd-dddd-dddd-dddddddddddd");
    private readonly GraphDatabaseFixture _servers;

    public GraphPairGuardConcurrencyTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }
}
