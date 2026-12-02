using MySqlConnector;

namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Classifies SQLite routes and rejects foreign connections and databases before graph execution.</summary>
[Collection(SqliteConfiguredRouteEnvironmentIsolation.Name)]
public sealed class SqliteGraphReferenceProviderTests
{
    /// <summary>An empty, private memory or URI data source stays an opaque connection route.</summary>
    [Theory]
    [InlineData("Data Source=")]
    [InlineData("Data Source=:memory:")]
    [InlineData("Data Source=file:uri-route?mode=memory")]
    [InlineData("Data Source=private-route;Mode=Memory")]
    public void CaptureAddress_ConnectionRoutes_UseOpaqueConnectionIdentity(
        string configuration
    )
    {
        // Arrange
        using var services = CreateServices();
        using var connection = new SqliteConnection(configuration);
        using var context = CreateContext(connection, services);
        var provider = new SqliteGraphReferenceProvider();

        // Act
        var address = provider.CaptureAddress(context);

        // Assert
        Assert.Equal("CONNECTION", address.Transport);
        Assert.Equal("main", address.Database);
        Assert.Equal(32, address.Endpoint.Length);
    }

    /// <summary>A named shared-memory store is scoped to the current process, not to one connection.</summary>
    [Fact]
    public void CaptureAddress_SharedMemoryRoute_IsSharedByEveryConnectionOfTheProcess()
    {
        // Arrange
        using var services = CreateServices();
        using var first = new SqliteConnection("Data Source=shared-route;Mode=Memory;Cache=Shared");
        using var second = new SqliteConnection("Data Source=shared-route;Mode=Memory;Cache=Shared");
        using var firstContext = CreateContext(first, services);
        using var secondContext = CreateContext(second, services);
        var provider = new SqliteGraphReferenceProvider();

        // Act
        var firstAddress = provider.CaptureAddress(firstContext);
        var secondAddress = provider.CaptureAddress(secondContext);

        // Assert
        Assert.Equal("SHARED-MEMORY", firstAddress.Transport);
        Assert.Equal(firstAddress, secondAddress);
        Assert.EndsWith("/shared-route", firstAddress.Endpoint, StringComparison.Ordinal);
    }

    /// <summary>Without a Host DataDirectory, the remaining spelling resolves against the current directory.</summary>
    [Fact]
    public void CaptureAddress_UnsetDataDirectory_ResolvesAgainstTheCurrentDirectory()
    {
        var previous = AppDomain.CurrentDomain.GetData("DataDirectory");

        try
        {
            // Arrange
            using var services = CreateServices();
            using var connection = new SqliteConnection("Data Source=|DataDirectory|unset-route.db");
            using var context = CreateContext(connection, services);
            var provider = new SqliteGraphReferenceProvider();
            AppDomain.CurrentDomain.SetData("DataDirectory", null);

            // Act
            var address = provider.CaptureAddress(context);

            // Assert
            Assert.Equal("FILE", address.Transport);
            Assert.Equal(Path.GetFullPath("unset-route.db"), address.Endpoint);
        }
        finally
        {
            AppDomain.CurrentDomain.SetData("DataDirectory", previous);
        }
    }

    /// <summary>An execution connection of another provider cannot satisfy a captured SQLite address.</summary>
    [Fact]
    public void ValidateExecutionAddress_ForeignConnection_RejectsTheProviderMismatch()
    {
        // Arrange
        using var services = CreateServices();
        using var connection = new SqliteConnection("Data Source=:memory:");
        using var context = CreateContext(connection, services);
        using var foreign = new MySqlConnection();
        var provider = new SqliteGraphReferenceProvider();
        var captured = provider.CaptureAddress(context);

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => provider.ValidateExecutionAddress(captured, foreign, "main"));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.ProviderMismatch,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);
    }

    /// <summary>The same connection on the configured main database is accepted.</summary>
    [Fact]
    public void ValidateExecutionAddress_SameConnectionAndMainDatabase_IsAccepted()
    {
        // Arrange
        using var services = CreateServices();
        using var connection = new SqliteConnection("Data Source=:memory:");
        using var context = CreateContext(connection, services);
        var provider = new SqliteGraphReferenceProvider();
        var captured = provider.CaptureAddress(context);

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => provider.ValidateExecutionAddress(captured, connection, "main"));

        // Assert
        Assert.Null(failure);
    }

    private static ServiceProvider CreateServices() => new ServiceCollection()
        .AddEntityFrameworkSqlite()
        .BuildServiceProvider();

    private static DbContext CreateContext(
        SqliteConnection connection,
        IServiceProvider services
    ) => new(
        new DbContextOptionsBuilder()
            .UseSqlite(connection)
            .UseInternalServiceProvider(services)
            .Options);
}
