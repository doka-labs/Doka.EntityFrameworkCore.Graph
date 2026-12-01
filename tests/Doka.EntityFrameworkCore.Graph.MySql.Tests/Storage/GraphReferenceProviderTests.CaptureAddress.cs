namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReferenceProviderTests
{
    [Theory]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;", 3306u)]
    [InlineData("Host=127.0.0.1;Initial Catalog=GraphReferences;Port=3306;", 3306u)]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Port=43127;", 43127u)]
    public void CaptureAddress_NativeConfiguration_ProjectsExactNonsecretAddressFields(
        string connectionString,
        uint port
    )
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create(connectionString);
        var provider = new MySqlGraphReferenceProvider();

        // Act
        var address = provider.CaptureAddress(context);

        // Assert
        Assert.Equal(1, address.Format);
        Assert.Equal("Doka.EntityFrameworkCore.MySql", address.Provider);
        Assert.Equal("TCP", address.Transport);
        Assert.Equal("127.0.0.1", address.Endpoint);
        Assert.Equal(port, address.Port);
        Assert.Equal("GraphReferences", address.Database);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    [Theory]
    [InlineData("Server=one,two;Database=GraphReferences;")]
    [InlineData("Server=/tmp/mysql.sock;Database=GraphReferences;")]
    [InlineData("Server=./mysql.sock;Database=GraphReferences;")]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Protocol=UnixSocket;")]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Protocol=Pipe;")]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Server Redirection Mode=Preferred;")]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Server Redirection Mode=Required;")]
    [InlineData("Database=GraphReferences;")]
    [InlineData("Server=127.0.0.1;")]
    public void CaptureAddress_UnsupportedRoutes_AreRejectedWithoutOpeningAConnection(
        string connectionString
    )
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create(connectionString);
        var provider = new MySqlGraphReferenceProvider();

        // Act
        var error = Assert.Throws<GraphQueryException>(() => provider.CaptureAddress(context));

        // Assert
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, error.Reason);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    [Fact]
    public void CaptureAddress_SecretsAndUnrelatedConnectionOptions_DoNotChangeTheReferenceNamespace()
    {
        // Arrange
        using var first = GraphReferenceTestContexts.Create();
        using var second = GraphReferenceTestContexts.Create(
            "Server=127.0.0.1;Database=GraphReferences;UserID=another;Password=hidden;Pooling=false;"
            + "Connection Timeout=7;Default Command Timeout=13;");

        var provider = new MySqlGraphReferenceProvider();

        // Act
        var firstAddress = provider.CaptureAddress(first);
        var secondAddress = provider.CaptureAddress(second);

        // Assert
        Assert.Equal(firstAddress, secondAddress);
        Assert.Equal(firstAddress.GetHashCode(), secondAddress.GetHashCode());
        Assert.DoesNotContain("hidden", firstAddress.ToString(), StringComparison.Ordinal);
        Assert.Equal(
            ConnectionState.Closed,
            second.Database.GetDbConnection()
                .State);
    }

    /// <summary>A changed immutable configuration on the same native connection cannot reuse an older route.</summary>
    [Theory]
    [InlineData("Server=localhost;Database=GraphReferences;")]
    [InlineData("Server=127.0.0.1;Database=graphreferences;")]
    [InlineData("Server=127.0.0.1;Database=Other;")]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Port=3307;")]
    public void CaptureAddress_SameConnectionReconfiguration_InvalidatesTheBoundAddress(
        string configuration
    )
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        var provider = new MySqlGraphReferenceProvider();
        var captured = provider.CaptureAddress(context);
        var native = Assert.IsType<MySqlConnection>(context.Database.GetDbConnection());

        // Act
        native.ConnectionString = configuration;
        var changed = provider.CaptureAddress(context);

        // WHY: Record.Exception completes this reconfiguration check before the enclosing context is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => provider.ValidateAddress(context, captured));

        // Assert
        Assert.NotEqual(captured, changed);
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Equal(ConnectionState.Closed, native.State);
    }
}
