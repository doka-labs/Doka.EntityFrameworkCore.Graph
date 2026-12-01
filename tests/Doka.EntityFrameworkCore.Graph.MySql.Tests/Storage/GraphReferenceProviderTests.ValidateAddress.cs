namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReferenceProviderTests
{
    [Theory]
    [InlineData("Server=localhost;Database=GraphReferences;")]
    [InlineData("Server=127.0.0.1;Database=graphreferences;")]
    [InlineData("Server=127.0.0.1;Database=Other;")]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Port=3307;")]
    public void ValidateAddress_AddressComparison_PreservesEndpointDatabaseAndPortDistinctions(
        string other
    )
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        using var changed = GraphReferenceTestContexts.Create(other);
        var provider = new MySqlGraphReferenceProvider();
        var captured = provider.CaptureAddress(context);

        // Act
        var error = Assert.Throws<InvalidOperationException>(() => provider.ValidateAddress(changed, captured));

        // Assert
        Assert.Contains("address", error.Message, StringComparison.Ordinal);
        Assert.NotEqual(captured, provider.CaptureAddress(changed));
    }

    /// <summary>A previously accepted connection cannot lend its cached projection to unsupported routing.</summary>
    [Theory]
    [InlineData("Server=one,two;Database=GraphReferences;")]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Protocol=UnixSocket;")]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Server Redirection Mode=Preferred;")]
    [InlineData("Server=127.0.0.1;Database=GraphReferences;Server Redirection Mode=Required;")]
    public void ValidateAddress_UnsupportedReconfiguration_CannotBorrowAPreviousProjection(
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

        // WHY: Record.Exception completes this reconfiguration check before the enclosing context is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => provider.ValidateAddress(context, captured));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(ConnectionState.Closed, native.State);
    }
}
