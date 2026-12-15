namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNativeCollationFactsTests
{
    /// <summary>Prevents copied noncharacter columns from acquiring an inherited Unicode collation.</summary>
    [Theory]
    [InlineData("native", false, false)]
    [InlineData("nodes", false, false)]
    [InlineData("originals", false, false)]
    [InlineData("both", false, false)]
    [InlineData("native", true, false)]
    [InlineData("nodes", true, false)]
    [InlineData("originals", true, false)]
    [InlineData("both", true, false)]
    [InlineData("native", false, true)]
    [InlineData("nodes", false, true)]
    [InlineData("originals", false, true)]
    [InlineData("both", false, true)]
    [InlineData("native", true, true)]
    [InlineData("nodes", true, true)]
    [InlineData("originals", true, true)]
    [InlineData("both", true, true)]
    public void Get_AdjacencyColumns_PreserveActualPhysicalCharacterAffinity(
        string layout,
        bool named,
        bool characterGuid
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, layout, named, characterGuid));

        // Act
        var access = named
            ? typeof(NamedFacetGraph)
            : typeof(SimpleFacetGraph);

        var descriptor = GraphModelMapping.Get(context.Model, access);
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var entities = descriptor.Adjacency!
            .Tables
            .Select(table => design.FindEntityType(table.EntityName)!)
            .ToArray();

        var pairs = CopiedPairs(descriptor, design);
        var operational = entities
            .SelectMany(entity => entity.GetProperties())
            .Where(property => property.FindAnnotation(GraphAdjacencyDescriptor.OperationalAnnotationName)
                ?.Value is true)
            .ToArray();

        var host = design.FindEntityType(typeof(FacetNode))!.FindProperty(nameof(FacetNode.StorageId))!;

        // Assert
        Assert.NotEmpty(pairs);
        Assert.Contains(pairs, pair => pair.Expected.Collation is null);
        Assert.Contains(pairs, pair => pair.Expected.Collation is "utf8mb4_unicode_ci");
        Assert.All(pairs, pair => AssertCopiedFacets(pair.Property, pair.Expected));
        Assert.All(operational, property => Assert.Null(property.GetCollation()));
        Assert.Equal(
            characterGuid
                ? "char(36)"
                : "binary(16)",
            host.GetColumnType());

        Assert.Equal("utf8mb4_unicode_ci", design.GetCollation());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Preserves a qualified finite collation that differs from the model default.</summary>
    [Theory]
    [InlineData("enum")]
    [InlineData("set")]
    public void Get_CopiedFiniteColumns_PreserveTheirDeclaredNativeBinaryCollation(
        string mode
    )
    {
        // Arrange
        var finiteType = mode is "enum"
            ? "enum('A','B') CHARACTER SET utf8mb4 COLLATE utf8mb4_bin"
            : "set('A','B') CHARACTER SET utf8mb4 COLLATE utf8mb4_bin";

        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(
            model,
            "both",
            false,
            characterGuid: true,
            finiteType: finiteType));

        // Act
        var descriptor = GraphModelMapping.Get(context.Model, typeof(SimpleFacetGraph));
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var pairs = CopiedPairs(descriptor, design);
        var expected = descriptor.NativeFacts!.Properties.Single(fact => fact.EntityName == typeof(FacetNode).FullName
            && fact.PropertyName == nameof(FacetNode.Id));

        // Assert
        Assert.Equal("utf8mb4_bin", expected.Collation);
        Assert.Equal("utf8mb4", expected.CharacterSet!.Value);
        Assert.Contains(pairs, pair => pair.Expected.Collation is "utf8mb4_bin");
        Assert.Contains(pairs, pair => pair.Expected.Collation is "utf8mb4_unicode_ci");
        Assert.All(pairs, pair => AssertCopiedFacets(pair.Property, pair.Expected));
        Assert.Equal("utf8mb4_unicode_ci", design.GetCollation());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
