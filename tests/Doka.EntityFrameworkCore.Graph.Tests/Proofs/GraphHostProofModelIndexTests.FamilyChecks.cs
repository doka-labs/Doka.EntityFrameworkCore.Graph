namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FamilyChecks_FamilySql_IsStableAcrossSourceDeclarationOrder(
        bool correlated
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(model => ConfigureFamilyVariant(
            model,
            correlated
                ? "correlated"
                : "branches",
            false));

        using var second = fixture.Create(model => ConfigureFamilyVariant(
            model,
            correlated
                ? "correlated"
                : "branches",
            true));

        // Act
        var left = FamilyChecks(first);
        var right = FamilyChecks(second);

        // Assert
        Assert.Equal(left, right);
        Assert.NotEmpty(left);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
