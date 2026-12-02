namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphInstalledObservedModelTests
{
    /// <summary>A complete maximal source key retains an unprefixed lookup instead of shrinking the source.</summary>
    [Fact]
    public void ObservedLayout_Full3072ByteSourceTuple_KeepsItsExactNonuniqueUnprefixedIndex()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(ConfigureWide);
        var definition = OfflineModelFixture.Descriptor<WideGraph>(context);
        var dependent = definition.Sources.Single(source => source.Kind is GraphSourceKind.Edge);

        // Act
        var observed = GraphWorksetDescriptor.ObservedLayout(definition, dependent, dependent.SourceKey!);
        var stored = definition.Workset.InstalledObserved(observed);

        // Assert
        var source = Assert.Single(stored.SourceIndex.Properties);
        Assert.Equal(3072, source.GetMaxLength());
        Assert.Equal(
            3072,
            observed
                .Fields[observed.PrimaryKey[0]]
                .Origin
                .GetMaxLength());

        Assert.Equal("L0", source.Name);
        Assert.False(stored.SourceIndex.IsUnique);
        Assert.DoesNotContain(stored.SourceIndex.Properties, field => field.Name == "OperationId");
        Assert.Equal(
            "varbinary(3072)",
            source.GetRelationalTypeMapping()
                .StoreType);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
