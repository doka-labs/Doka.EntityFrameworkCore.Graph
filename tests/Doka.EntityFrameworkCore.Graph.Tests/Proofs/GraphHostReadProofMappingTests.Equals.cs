namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofMappingTests
{
    /// <summary>Keeps physical fact equality stable across separately materialized selected codecs.</summary>
    [Fact]
    public void Equals_SelectedConverterInstances_DoNotChangePhysicalNativeColumnFactEquality()
    {
        // Arrange
        var first = new GraphNativePropertyFacts(
            "Owner",
            "Kind",
            "Owners",
            null,
            "Kind",
            "tinyint unsigned",
            null,
            typeof(byte),
            false,
            null,
            null,
            null,
            null)
        {
            SelectedValueConverter = new EnumToNumberConverter<EdgeKind, byte>(),
        };

        var second = first with { SelectedValueConverter = new EnumToNumberConverter<EdgeKind, byte>() };

        // Act
        var same = first.Equals(second);
        var equalHash = first.GetHashCode() == second.GetHashCode();
        var distinct = new[] { first, second }
            .Distinct()
            .ToArray();

        // Assert
        Assert.NotSame(first.SelectedValueConverter, second.SelectedValueConverter);
        Assert.True(same);
        Assert.True(equalHash);
        Assert.Single(distinct);
    }
}
