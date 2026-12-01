namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
    [Theory]
    [InlineData("bit(1)", 1)]
    [InlineData("bit(64)", 64)]
    [InlineData("bit(0)", null)]
    [InlineData("bit(8) unsigned", null)]
    [InlineData("decimal(8,2)", null)]
    public void DeclaredSize_NativePositiveSingleFacetReader_KeepsItsClosedExistingGrammar(
        string storeType,
        int? expected
    )
    {
        // Arrange
        var actualType = storeType;

        // Act
        var actual = MySqlGraphIdentityFacts.DeclaredSize(actualType);

        // Assert
        Assert.Equal(expected, actual);
    }
}
