namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Protects scalar value domains against native CTAS type/facet conversion.</summary>
public sealed class GraphResultBasisSchemaTests
{
    [Fact]
    public void Same_VarcharToCharCopy_DoesNotQualifyEvenWhenClrAndDeclaredWidthMatch()
    {
        // Arrange
        var source = new Column("VARCHAR", typeof(string), 80);
        var copied = new Column("CHAR", typeof(string), 80);

        // Act
        var qualified = GraphQueryPageBasisSchema.Same([source], [copied], false);

        // Assert
        Assert.False(qualified);
    }

    [Fact]
    public void Same_NarrowedNativeDecimalScale_DoesNotQualify()
    {
        // Arrange
        var source = new Column("DECIMAL", typeof(decimal), precision: 20, scale: 6);
        var copied = new Column("DECIMAL", typeof(decimal), precision: 20, scale: 3);

        // Act
        var qualified = GraphQueryPageBasisSchema.Same([source], [copied], false);

        // Assert
        Assert.False(qualified);
    }

    [Fact]
    public void Same_SqliteNativeIntegerAffinitySpelling_KeepsTheSameScalarDomain()
    {
        // Arrange
        var source = new Column("INTEGER", typeof(long));
        var copied = new Column("INT", typeof(long));

        // Act
        var qualified = GraphQueryPageBasisSchema.Same([source], [copied], true);

        // Assert
        Assert.True(qualified);
    }

    [Fact]
    public void Inspect_ActualNumericModelKeyWithTextProviderMapping_DoesNotQualifyAsNativeNumericOrder()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasicHost(model);
            model
                .Entity<BasicNode>()
                .Property(row => row.Rank)
                .HasConversion<string>()
                .HasMaxLength(64);
        });

        var mapping = context.Model.FindEntityType(typeof(BasicNode))!.FindProperty(nameof(BasicNode.Rank))!
            .GetRelationalTypeMapping();

        var layout = new GraphRelationalInputProjectionLayout([0, 0], [mapping.StoreType])
        {
            PhysicalAliases = ["Code"],
            Mappings = [mapping],
            RepeatableNativeEvaluation = true,
            StableNativeValues = true,
            TotalNativeProjection = true,
        };

        Expression<Func<BasicNode, int>> key = row => row.Rank;

        // Act
        var qualified = GraphResultBasisQualification.Inspect(layout, [new GraphQueryOrder(key, false)], true, true);

        // Assert
        Assert.Equal(typeof(int), mapping.ClrType);
        Assert.Equal(typeof(string), mapping.Converter!.ProviderClrType);
        Assert.False(qualified);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(null, true)]
    public void Qualify_FullIntegerOrderIndex_PreservesRawNativeNullableColumnOrder(
        bool? nullable,
        bool expected
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasicHost);
        var mapping = context.Model.FindEntityType(typeof(BasicNode))!.FindProperty(nameof(BasicNode.Rank))!
            .GetRelationalTypeMapping();

        var layout = new GraphRelationalInputProjectionLayout([0, 0], [mapping.StoreType])
        {
            PhysicalAliases = ["Rank"],
            Mappings = [mapping],
        };

        Expression<Func<BasicNode, int>> key = row => row.Rank;
        var source = new Column("INTEGER", typeof(int), nullable: nullable);

        // Act
        var fields = GraphResultBasisOrderIndex.Qualify(
            layout,
            [new GraphQueryOrder(key, true)],
            [source],
            facts => facts.Count == 1,
            ordinal => "p" + ordinal);

        // Assert
        Assert.Equal(expected, fields.Count != 0);

        if (expected)
        {
            Assert.Equal("p0 DESC", Assert.Single(fields));
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private sealed class Column : DbColumn
    {
        internal Column(
            string name,
            Type type,
            int? size = null,
            int? precision = null,
            int? scale = null,
            bool? nullable = null
        )
        {
            DataTypeName = name;
            DataType = type;
            ColumnSize = size;
            NumericPrecision = precision;
            NumericScale = scale;
            AllowDBNull = nullable;
        }
    }
}
