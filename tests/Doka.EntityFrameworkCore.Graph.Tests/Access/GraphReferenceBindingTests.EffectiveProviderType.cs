namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphReferenceBindingTests
{
    [Fact]
    public void EffectiveProviderType_AConfiguredConverter_ProvesProviderTypeBeforeConventionTypeMappingIsInitialized()
    {
        // Arrange
        var model = new ModelBuilder();
        model
            .Entity<ComparisonFirstPrincipal>()
            .HasKey(row => row.Id);

        var property = model
            .Entity<ComparisonFirstPrincipal>()
            .Property(row => row.Id)
            .HasConversion(value => value.Length, value => new string('x', value))
            .Metadata;

        property.SetProviderValueComparer(
            new ValueComparer<int>(
                (left, right) => left == right,
                value => value.GetHashCode(),
                value => value));

        // Act
        var provider = GraphKeyComparisonDescriptor.EffectiveProviderType(property);
        var comparer = GraphKeyComparisonDescriptor.ResolveComparer(
            GraphKeyComparisonChannel.Provider,
            (IProperty)property,
            (IProperty)property);

        // Assert
        Assert.Null(property.FindTypeMapping());
        Assert.Equal(typeof(int), provider);
        Assert.Equal(typeof(int), comparer.Type);
        Assert.True(comparer.Equals(3, 3));
    }
}
