namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
    [Fact]
    public void GraphHostProofModelIndex_NativeDecimalFamily_ReportsTheConcreteUnrepresentable65DigitLimit()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<decimal>(
            model,
            "decimal(65,0)",
            "decimal(65,30)",
            "decimal(65,30)",
            false));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => context.Model);

        // Assert
        var mapping = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.NativeFacetUnsupported, mapping.Reason);
        Assert.Contains("95", mapping.Message, StringComparison.Ordinal);
        Assert.Contains("65", mapping.Message, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("enum('a') CHARACTER SET utf8mb4", "enum('b') CHARACTER SET utf8mb4")]
    [InlineData("enum('a') COLLATE utf8mb4_bin", "enum('b') COLLATE utf8mb4_unicode_ci")]
    [InlineData("enum('a') CHARACTER SET binary COLLATE binary", "enum('b') CHARACTER SET binary COLLATE binary")]
    public void GraphHostProofModelIndex_UnqualifiedOrIncompatibleFiniteNativeDomains_FailBeforeIo(
        string first,
        string second
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<string>(
            model,
            first,
            second,
            first,
            false));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => context.Model);

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.NativeFacetUnsupported,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
