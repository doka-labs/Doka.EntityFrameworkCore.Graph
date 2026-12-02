namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReferenceProviderTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InGraph_BorrowedConnectionAndDataSourceRoutes_UseTheActualSelectedNativeConnection(
        bool dataSource
    )
    {
        // Arrange
        const string connectionString = "Server=127.0.0.1;Database=GraphReferences;UserID=offline;GuidFormat=Binary16;";
        using var borrowed = new MySqlConnection(connectionString);
        using var source = new MySqlDataSourceBuilder(connectionString).Build();
        var builder = new DbContextOptionsBuilder<NativeContext>();
        var version = MySqlServerVersion.MariaDb(new Version(12, 3, 3));

        if (dataSource)
        {
            builder.UseMySql(source, version, native => native.UseGraphs());
        }
        else
        {
            builder.UseMySql(borrowed, version, native => native.UseGraphs());
        }

        builder.AddInterceptors(new GraphReferenceTestContexts.ReferenceConnectionGuard());
        var registrations = new ServiceCollection();

        foreach (var extension in builder.Options.Extensions)
        {
            extension.ApplyServices(registrations);
        }

        // WHY: These owned transport-only profiles need no Core replacements. Their actual native
        // services have a test lifetime instead of occupying EF's process-wide provider cache.
        using var services = registrations.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        builder.UseInternalServiceProvider(services);
        using var context = new NativeContext(builder.Options);
        var actual = context.GetService<IRelationalConnection>()
            .DbConnection;

        // Act
        var reference = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Reference;

        // Assert
        Assert.Equal("GraphReferences", reference.Domain!.StoreAddress.Database);
        Assert.Equal("127.0.0.1", reference.Domain.StoreAddress.Endpoint);
        Assert.Equal(ConnectionState.Closed, actual.State);
        Assert.Same(
            actual,
            context.GetService<IRelationalConnection>()
                .DbConnection);

        if (!dataSource)
        {
            Assert.Same(borrowed, actual);
        }
    }
}
