namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Names one explicit PostgreSQL route and rejects routes without stable session ownership.</summary>
public sealed class PostgresGraphReferenceProviderTests
{
    /// <summary>A TCP host and a Unix socket directory become distinct explicit route transports.</summary>
    [Theory]
    [InlineData("Host=db.example;Port=5433;Database=graph", "TCP", "db.example", 5433u)]
    [InlineData("Host=/var/run/postgresql;Database=graph", "UNIX", "/var/run/postgresql", 5432u)]
    public void CaptureAddress_ExplicitRoute_NamesItsTransportEndpointAndDatabase(
        string configuration,
        string transport,
        string endpoint,
        uint port
    )
    {
        // Arrange
        using var connection = new NpgsqlConnection(configuration);
        using var context = CreateContext(connection);
        var provider = new PostgresGraphReferenceProvider();

        // Act
        var address = provider.CaptureAddress(context);

        // Assert
        Assert.Equal(transport, address.Transport);
        Assert.Equal(endpoint, address.Endpoint);
        Assert.Equal(port, address.Port);
        Assert.Equal("graph", address.Database);
    }

    /// <summary>Multiplexing, a multi-host endpoint and a missing database are not one stable route.</summary>
    [Theory]
    [InlineData("Host=db.example;Database=graph;Multiplexing=true")]
    [InlineData("Host=first.example,second.example;Database=graph")]
    [InlineData("Host=db.example")]
    public void CaptureAddress_RouteWithoutStableOwnership_IsRejected(
        string configuration
    )
    {
        // Arrange
        using var connection = new NpgsqlConnection(configuration);
        using var context = CreateContext(connection);
        var provider = new PostgresGraphReferenceProvider();

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => provider.CaptureAddress(context));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);
    }

    /// <summary>An execution connection on another database cannot satisfy the captured route.</summary>
    [Fact]
    public void ValidateExecutionAddress_OtherDatabase_IsASessionChange()
    {
        // Arrange
        using var connection = new NpgsqlConnection("Host=db.example;Database=graph");
        using var context = CreateContext(connection);
        var provider = new PostgresGraphReferenceProvider();
        var captured = provider.CaptureAddress(context);

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => provider.ValidateExecutionAddress(captured, connection, "other"));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);
    }

    /// <summary>The same route on its configured database is accepted.</summary>
    [Fact]
    public void ValidateExecutionAddress_SameRouteAndDatabase_IsAccepted()
    {
        // Arrange
        using var connection = new NpgsqlConnection("Host=db.example;Database=graph");
        using var context = CreateContext(connection);
        var provider = new PostgresGraphReferenceProvider();
        var captured = provider.CaptureAddress(context);

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => provider.ValidateExecutionAddress(captured, connection, "graph"));

        // Assert
        Assert.Null(failure);
    }

    /// <summary>An execution connection of another provider cannot satisfy a PostgreSQL route.</summary>
    [Fact]
    public void ValidateExecutionAddress_ForeignConnection_IsRejected()
    {
        // Arrange
        using var connection = new NpgsqlConnection("Host=db.example;Database=graph");
        using var context = CreateContext(connection);
        using var foreign = new SqliteConnection("Data Source=:memory:");
        var provider = new PostgresGraphReferenceProvider();
        var captured = provider.CaptureAddress(context);

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => provider.ValidateExecutionAddress(captured, foreign, "graph"));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);
    }

    // WHY: A Host-supplied connection object reaches the graph route check without EF building a data source.
    private static DbContext CreateContext(
        NpgsqlConnection connection
    ) => new(
        new DbContextOptionsBuilder()
            .UseNpgsql(connection)
            .Options);
}
