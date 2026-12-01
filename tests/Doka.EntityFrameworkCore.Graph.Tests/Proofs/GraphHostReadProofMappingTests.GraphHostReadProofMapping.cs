namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofMappingTests
{
    /// <summary>
    /// Rejects incomplete ownership, foreign domains and selectors that do not name existing sources.
    /// </summary>
    [Theory]
    [InlineData("missing-version")]
    [InlineData("missing-incarnation")]
    [InlineData("no-owner")]
    [InlineData("wrong-kind")]
    [InlineData("wrong-domain")]
    [InlineData("wrong-root")]
    [InlineData("missing-domain")]
    [InlineData("fixed-row-domain")]
    [InlineData("duplicate-private")]
    public void GraphHostReadProofMapping_IncompleteOrForeignCoverage_NeverBecomesAFiniteProof(
        string mode
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, mode));

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => context.Model);

        // Assert
        Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
