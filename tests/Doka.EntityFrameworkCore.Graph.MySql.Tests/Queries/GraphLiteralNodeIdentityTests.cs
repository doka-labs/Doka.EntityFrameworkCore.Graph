namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLiteralNodeIdentityTests
{
    private static readonly string[] s_expectedStringLiteralGroupGroupsLiteralUserGroups =
        ["LiteralGroupGroups", "LiteralUserGroups"];

    private readonly GraphDatabaseFixture _fixture;

    public GraphLiteralNodeIdentityTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }
}
