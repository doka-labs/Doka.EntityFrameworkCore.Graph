namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReferenceProviderTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("Other")]
    public void ValidateExecutionAddress_RuntimeDatabaseEvidence_MustMatchEvenWhenThePublicConfigurationMatches(
        string? database
    )
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        var provider = new MySqlGraphReferenceProvider();
        var captured = provider.CaptureAddress(context);

        // Act
        var error = Assert.Throws<InvalidOperationException>(() => provider.ValidateExecutionAddress(
            captured,
            context.Database.GetDbConnection(),
            database));

        // Assert
        Assert.Contains("database", error.Message, StringComparison.Ordinal);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    [Fact]
    public void ValidateExecutionAddress_MatchingExecutionProjection_DoesNotOpenAClosedNativeConnection()
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        var provider = new MySqlGraphReferenceProvider();
        var captured = provider.CaptureAddress(context);

        // Act
        var error = Record.Exception(() => provider.ValidateExecutionAddress(
            captured,

            // WHY: Record.Exception completes this address check before the enclosing context is disposed.
            // ReSharper disable once AccessToDisposedClosure
            context.Database.GetDbConnection(),
            "GraphReferences"));

        // Assert
        Assert.Null(error);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }

    [Fact]
    public void ValidateExecutionAddress_OpaqueConnectionDisplayFields_CannotClaimANativeAddressNamespace()
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        using var opaque = new OpaqueReferenceConnection();
        var provider = new MySqlGraphReferenceProvider();
        var captured = provider.CaptureAddress(context);

        // Act
        var error = Assert.Throws<GraphQueryException>(() =>
            provider.ValidateExecutionAddress(captured, opaque, "GraphReferences"));

        // Assert
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, error.Reason);
        Assert.Equal(ConnectionState.Closed, opaque.State);
    }
}
