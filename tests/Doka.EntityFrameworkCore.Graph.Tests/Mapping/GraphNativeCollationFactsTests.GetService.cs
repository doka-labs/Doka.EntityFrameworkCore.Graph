namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphNativeCollationFactsTests
{
    /// <summary>Preserves the existing captured facet authority for character and noncharacter mappings.</summary>
    [Theory]
    [InlineData("guid-binary", false)]
    [InlineData("guid-char", true)]
    [InlineData("string-binary", false)]
    [InlineData("string-char", true)]
    [InlineData("enum", true)]
    [InlineData("set", true)]
    [InlineData("integer", false)]
    [InlineData("datetime", false)]
    public void GetService_CapturedNativeFacets_FollowTheStoreMappingInsteadOfTheClrType(
        string mode,
        bool character
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model
                .HasCharSet("utf8mb4")
                .UseCollation("utf8mb4_unicode_ci");

            switch (mode)
            {
                case "guid-binary":
                    model
                        .Entity<BasicScope>()
                        .Property<Guid>("Facet")
                        .HasColumnType("binary(16)");

                    break;
                case "guid-char":
                    model
                        .Entity<BasicScope>()
                        .Property<Guid>("Facet")
                        .HasColumnType("char(36)");

                    break;
                case "string-binary":
                    model
                        .Entity<BasicScope>()
                        .Property<string>("Facet")
                        .HasColumnType("varbinary(64)")
                        .HasConversion(
                            new ValueConverter<string, byte[]>(
                                value => Encoding.UTF8.GetBytes(value),
                                value => Encoding.UTF8.GetString(value)));

                    break;
                case "string-char":
                    model
                        .Entity<BasicScope>()
                        .Property<string>("Facet")
                        .HasColumnType("varchar(64)");

                    break;
                case "enum":
                    model
                        .Entity<BasicScope>()
                        .Property<string>("Facet")
                        .HasColumnType("enum('A','B')");

                    break;
                case "set":
                    model
                        .Entity<BasicScope>()
                        .Property<string>("Facet")
                        .HasColumnType("set('A','B')");

                    break;
                case "integer":
                    model
                        .Entity<BasicScope>()
                        .Property<int>("Facet")
                        .HasColumnType("int");

                    break;
                case "datetime":
                    model
                        .Entity<BasicScope>()
                        .Property<DateTime>("Facet")
                        .HasColumnType("datetime(6)");

                    break;
            }
        });

        // Act
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var property = (IConventionProperty)design.FindEntityType(typeof(BasicScope))!.FindProperty("Facet")!;
        var policy = context
            .GetService<IEnumerable<IGraphProviderModelPolicy>>()
            .Single();

        var facts = policy.CaptureFixedAddress(property);

        // Assert
        Assert.Equal(
            character
                ? "utf8mb4_unicode_ci"
                : null,
            facts.Collation);

        Assert.Equal(
            character
                ? "utf8mb4"
                : null,
            facts.CharacterSet?.Value);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
