namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNativeCollationFactsTests
{
    /// <summary>Retains explicit charset intent without inventing an inherited charset for an override.</summary>
    [Theory]
    [InlineData("column", null)]
    [InlineData("column-explicit", "ascii")]
    [InlineData("column-conflict", "utf8mb4")]
    [InlineData("table", null)]
    [InlineData("table-explicit", "ascii")]
    [InlineData("table-conflict", "utf8mb4")]
    public void CaptureFixedAddress_MoreSpecificCollations_DoNotClaimAnUnqualifiedInheritedCharset(
        string mode,
        string? expectedCharset
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var model = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        var entity = model
            .Entity<FacetScope>()
            .ToTable("FacetProvenance")
            .UseStorageEngine("InnoDB");

        entity.HasKey(row => row.Id);
        var column = entity
            .Property<string>("Facet")
            .HasColumnType("varchar(64)");

        if (mode.StartsWith("column", StringComparison.Ordinal))
        {
            column.UseCollation("ascii_bin");

            if (expectedCharset is not null)
            {
                column.HasAnnotation("Doka:MySql:CharSet", expectedCharset);
            }
        }
        else
        {
            entity.HasAnnotation(RelationalAnnotationNames.Collation, "ascii_bin");

            if (expectedCharset is not null)
            {
                entity.HasCharSet(expectedCharset);
            }
        }

        var property = (IConventionProperty)model.Model.FindEntityType(typeof(FacetScope))!.FindProperty("Facet")!;
        var policy = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        // Act
        var captured = policy.CaptureFixedAddress(property);

        // Assert
        Assert.Equal("ascii_bin", captured.Collation);
        Assert.Equal(expectedCharset, captured.CharacterSet?.Value);
        Assert.Equal(
            expectedCharset,
            mode.StartsWith("column", StringComparison.Ordinal)
                ? property.FindAnnotation("Doka:MySql:CharSet")
                    ?.Value
                : property.DeclaringType.FindAnnotation("Doka:MySql:CharSet")
                    ?.Value);

        Assert.Equal("utf8mb4_unicode_ci", model.Model.GetCollation());
        Assert.Equal("utf8mb4", model.Model.FindAnnotation("Doka:MySql:CharSet")!.Value);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Rejects conflicting same-column declarations before replacing explicitly configured intent.</summary>
    [Fact]
    public void CaptureFixedAddress_ConflictingInlineAndMappedCharsets_CannotSilentlyReplaceTheExplicitColumnCharset()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(MappingDefinitions.ConfigureBasic);
        var model = new ModelBuilder(
            context
                .GetService<IConventionSetBuilder>()
                .CreateConventionSet());

        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<FacetScope>()
            .ToTable("FacetCharsetConflict")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<FacetScope>()
            .Property<string>("Facet")
            .HasColumnType("enum('A') CHARACTER SET ascii COLLATE ascii_bin")
            .HasAnnotation("Doka:MySql:CharSet", "utf8mb4");

        var property = (IConventionProperty)model.Model.FindEntityType(typeof(FacetScope))!.FindProperty("Facet")!;
        var policy = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        // Act
        var failure = Record.Exception(() => policy.CaptureFixedAddress(property));

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.NativeFacetUnsupported,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);

        Assert.Equal("utf8mb4", property.FindAnnotation("Doka:MySql:CharSet")!.Value);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
