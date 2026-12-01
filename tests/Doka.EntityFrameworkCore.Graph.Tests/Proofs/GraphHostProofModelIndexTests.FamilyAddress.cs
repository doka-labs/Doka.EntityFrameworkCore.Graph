namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
    [Theory]
    [InlineData("varchar(16)", "varchar(64)", "varchar(64)", false)]
    [InlineData("varchar(64)", "varchar(16)", "varchar(64)", true)]
    [InlineData("varchar(64)", "varchar(16)", "varchar(64)", false)]
    [InlineData("char(8)", "char(16)", "varchar(16)", false)]
    [InlineData("char(8)", "char(16)", "varchar(16)", true)]
    [InlineData("char(16)", "char(16)", "char(16)", false)]
    public void FamilyAddress_NativeStringFamily_KeepsFullWidthCharsetCollationAndPadding(
        string firstType,
        string secondType,
        string expected,
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<string>(
            model,
            firstType,
            secondType,
            secondType,
            reverse));

        // Act
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal(expected, property.GetColumnType());
        Assert.Equal("utf8mb4_unicode_ci", property.GetCollation());
        Assert.Equal(
            expected.StartsWith("char", StringComparison.Ordinal),
            property
                .GetColumnType()
                .StartsWith("char", StringComparison.Ordinal));

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void FamilyAddress_NativeDecimalFamily_PreservesIntegerCapacityScaleAndUnsignedPosition(
        bool isUnsigned,
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        var suffix = isUnsigned
            ? " unsigned"
            : "";

        using var context = fixture.Create(model => ConfigureRepresentation<decimal>(
            model,
            $$"""decimal(10,2){{suffix}}""",
            $$"""decimal(10,4){{suffix}}""",
            $$"""decimal(12,4){{suffix}}""",
            reverse));

        // Act
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal($$"""decimal(12,4){{suffix}}""", property.GetColumnType());
        Assert.Equal(12, property.GetPrecision());
        Assert.Equal(4, property.GetScale());
        Assert.DoesNotContain("unsigned(", property.GetColumnType(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FamilyAddress_DecimalFamiliesThatAlready_QualifyKeepNegativeValuesFromEverySignedMember(
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<decimal>(
            model,
            "decimal(10,2) unsigned",
            "decimal(10,4)",
            "decimal(12,4)",
            reverse));

        // Act
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal("decimal(12,4)", property.GetColumnType());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void FamilyAddress_NativeTemporalFamily_RetainsTheFinestAvailableFractionalPrecision()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<DateTime>(
            model,
            "datetime(3)",
            "datetime(6)",
            "datetime(6)",
            false));

        // Act
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal("datetime(6)", property.GetColumnType());
        Assert.Equal(6, property.GetPrecision());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("varbinary(8)", "varbinary(16)", "varbinary(16)")]
    [InlineData("binary(8)", "binary(16)", "varbinary(16)")]
    [InlineData("binary(16)", "binary(16)", "binary(16)")]
    public void FamilyAddress_NativeBinaryFamily_PreservesOriginalBytesWithoutNewFixedWidthPadding(
        string first,
        string second,
        string expected
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<byte[]>(
            model,
            first,
            second,
            second,
            false));

        // Act
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal(expected, property.GetColumnType());
        Assert.Equal(16, property.GetMaxLength());
        Assert.Null(property.GetCollation());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FamilyAddress_BitFamilies_PreserveTheFullNativeWidthThroughTheSharedFacetReader(
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<ulong>(
            model,
            "bit(8)",
            "bit(16)",
            "bit(16)",
            reverse));

        // Act
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal("bit(16)", property.GetColumnType());
        Assert.Equal(16, property.GetMaxLength());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void FamilyAddress_AConvertedFamily_KeepsItsModelProviderTypesAndCompleteNativeCapacity()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            ConfigureRepresentation<long>(model, "varchar(16)", "varchar(64)", "varchar(64)", false);
            model
                .Entity<RangeA<long>>()
                .Property(row => row.Id)
                .HasConversion<string>();

            model
                .Entity<RangeB<long>>()
                .Property(row => row.Id)
                .HasConversion<string>();

            model
                .Entity<RangeNode<long>>()
                .Property(row => row.GraphId)
                .HasConversion<string>();
        });

        // Act
        var property = FamilyAddress(context, 1);
        var converter = property.GetValueConverter();

        // Assert
        Assert.Equal(typeof(long), property.ClrType);
        Assert.NotNull(converter);
        Assert.Equal(typeof(long), converter.ModelClrType);
        Assert.Equal(typeof(string), converter.ProviderClrType);
        Assert.Equal("varchar(64)", property.GetColumnType());
        Assert.Equal("utf8mb4_unicode_ci", property.GetCollation());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FamilyAddress_QuotedLabelCase_IsDataWhenFiniteDeclarationsDiffer(
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<string>(
            model,
            "enum('a')",
            "enum('A')",
            "enum('a')",
            reverse));

        // Act
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal("varchar(1)", property.GetColumnType());
        Assert.Equal("utf8mb4_unicode_ci", property.GetCollation());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("enum('a','b')", "enum('a','b')")]
    [InlineData("set('a','b')", "set('a','b')")]
    public void FamilyAddress_Exactly_EqualNativeFiniteDeclarationsKeepTheirExistingStorage(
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
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal(first, property.GetColumnType());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FamilyAddress_ExplicitFiniteDomainAttributes_AreTheSameSourceAndDestinationAuthority(
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        const string domain = " CHARACTER SET latin1 COLLATE latin1_bin";
        using var context = fixture.Create(model => ConfigureRepresentation<string>(
            model,
            $$"""enum('a'){{domain}}""",
            $$"""enum('A'){{domain}}""",
            $$"""enum('a'){{domain}}""",
            reverse));

        // Act
        var property = FamilyAddress(context, 1);
        var descriptor = GraphModelMapping.Get(context.Model, typeof(RangeGraph<string>));
        var sourceName = context.Model.FindEntityType(typeof(RangeA<string>))!.Name;
        var sourceFacts = descriptor.NativeFacts!
            .Properties
            .Where(fact => fact.PropertyName == "Id"
                && fact.EntityName == sourceName)
            .ToArray();

        // Assert
        Assert.Equal("varchar(1)", property.GetColumnType());
        Assert.Equal("latin1_bin", property.GetCollation());
        Assert.NotEmpty(sourceFacts);
        Assert.All(
            sourceFacts,
            fact =>
            {
                Assert.Equal("latin1_bin", fact.Collation);
                Assert.NotNull(fact.CharacterSet);
                Assert.Equal("latin1", fact.CharacterSet.Value);
            });

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(300)]
    [InlineData(767)]
    public void FamilyAddress_FiniteCapacity_KeepsMariaDbValuesWithoutAnArtificial255CharacterCeiling(
        int count
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        var first = $$"""enum('{{new string('a', count)}}')""";
        using var context = fixture.Create(model => ConfigureRepresentation<string>(
            model,
            first,
            "enum('b')",
            first,
            false));

        // Act
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal($$"""varchar({{count.ToString(CultureInfo.InvariantCulture)}})""", property.GetColumnType());
        Assert.Equal(count, property.GetMaxLength());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData("char(36)", true)]
    [InlineData("varchar(36)", true)]
    [InlineData("binary(16)", false)]
    [InlineData("uuid", false)]
    public void FamilyAddress_GuidFamilyCollations_FollowActualTextStorageInsteadOfTransportType(
        string storeType,
        bool text
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<Guid>(
            model,
            storeType,
            storeType,
            storeType,
            false));

        // Act
        var property = FamilyAddress(context, 1);
        var source = context.Model.FindEntityType(typeof(RangeA<Guid>))!.FindProperty("Id")!;
        var native = source.GetRelationalTypeMapping();

        // Assert
        Assert.Equal(typeof(Guid), property.ClrType);
        Assert.Equal(storeType, property.GetColumnType());
        Assert.Equal(
            text
                ? "utf8mb4_unicode_ci"
                : null,
            property.GetCollation());

        Assert.Equal(
            storeType is "binary(16)"
                ? typeof(Guid)
                : typeof(string),
            native.Converter?.ProviderClrType ?? native.ClrType);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void FamilyAddress_NativeCharacterProviderValues_RetainTheirActualTextCollationAndWidth()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureRepresentation<char>(
            model,
            "char(1)",
            "char(1)",
            "char(1)",
            false));

        // Act
        var property = FamilyAddress(context, 1);

        // Assert
        Assert.Equal(typeof(char), property.ClrType);
        Assert.Equal("char(1)", property.GetColumnType());
        Assert.Equal("utf8mb4_unicode_ci", property.GetCollation());
        Assert.Equal(1, property.GetMaxLength());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
