namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReferenceStoreBindingTests
{
    [Fact]
    public void InGraph_FreshBindingAfterReconfiguration_CapturesTheNewNamespace()
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        var copied = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Reference;

        context.Database.SetConnectionString("Server=127.0.0.1;Database=Other;UserID=offline;");

        // Act
        var fresh = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Reference;

        // Assert
        Assert.NotEqual(copied, fresh);
        Assert.Equal("GraphReferences", copied.Domain!.StoreAddress.Database);
        Assert.Equal("Other", fresh.Domain!.StoreAddress.Database);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }
}
