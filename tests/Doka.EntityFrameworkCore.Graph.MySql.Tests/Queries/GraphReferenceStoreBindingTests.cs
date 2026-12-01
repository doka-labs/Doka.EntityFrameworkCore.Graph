namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReferenceStoreBindingTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphReferenceStoreBindingTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }
}
