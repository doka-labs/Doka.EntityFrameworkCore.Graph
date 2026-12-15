namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Sizes PostgreSQL lookup tuples and renders collation clauses and long offset support.</summary>
public sealed class PostgresGraphWorkspaceDialectTests
{
    /// <summary>
    /// The standard build profile admits 1 to 32 bounded coordinates whose tuple fits PostgreSQL's B-tree item limit.
    /// </summary>
    [Theory]
    [InlineData("bigint", 1, null, true)]
    [InlineData("bigint", 32, null, true)]
    [InlineData("bigint", 33, null, false)]
    [InlineData("bigint", 0, null, false)]
    [InlineData("varchar(100)", 1, 100, true)]
    [InlineData("varchar(1000)", 1, 1000, false)]
    [InlineData("text", 1, null, false)]
    public void CanIndexLookup_StandardBuildProfile_AdmitsOnlyBoundedTuplesWithinTheItemLimit(
        string storeType,
        int count,
        int? maxLength,
        bool expected
    )
    {
        // Arrange
        var coordinates = Enumerable
            .Range(0, count)
            .Select(_ => Coordinate(storeType, maxLength))
            .ToArray();

        // Act
        var indexable = PostgresGraphWorkspaceDialect.Instance.CanIndexLookup(coordinates);

        // Assert
        Assert.Equal(expected, indexable);
    }

    /// <summary>
    /// Each bounded scalar adds its aligned width to the aligned header with the full null bitmap.
    /// </summary>
    [Theory]
    [InlineData("boolean", null, 24L)]
    [InlineData("smallint", null, 24L)]
    [InlineData("integer", null, 24L)]
    [InlineData("real", null, 24L)]
    [InlineData("bigint", null, 24L)]
    [InlineData("double precision", null, 24L)]
    [InlineData("uuid", null, 32L)]
    [InlineData("varchar(10)", 10, 64L)]
    [InlineData("character(10)", 10, 64L)]
    [InlineData("character varying", null, null)]
    [InlineData("numeric(10,2)", null, null)]
    public void CompleteTupleBytes_OneCoordinate_AddsItsAlignedNativeWidth(
        string storeType,
        int? maxLength,
        long? expected
    )
    {
        // Arrange
        GraphNativeValueFacts[] coordinates = [Coordinate(storeType, maxLength)];

        // Act
        var bytes = PostgresGraphWorkspaceDialect.CompleteTupleBytes(coordinates, 32, 4);

        // Assert
        Assert.Equal(expected, bytes);
    }

    /// <summary>A declared collation becomes a schema-qualified delimited COLLATE clause; none adds nothing.</summary>
    [Theory]
    [InlineData("C", null, " COLLATE \"C\"")]
    [InlineData("german", "public", " COLLATE public.german")]
    [InlineData(null, null, "")]
    public void CollationSql_DeclaredCollation_IsDelimitedOrOmitted(
        string? collation,
        string? schema,
        string expected
    )
    {
        // Arrange
        using var context = CreateContext();
        var value = new GraphNativeValueFacts(
            "text",
            typeof(string),
            null,
            null,
            null,
            null,
            collation,
            null)
        {
            CollationSchema = schema,
        };

        // Act
        var sql = PostgresGraphWorkspaceDialect.Instance.CollationSql(
            value,
            context.GetService<ISqlGenerationHelper>());

        // Assert
        Assert.Equal(expected, sql);
    }

    /// <summary>Without graph paging compilation, PostgreSQL long offsets are not claimed.</summary>
    [Fact]
    public void SupportsLongOffsets_WithoutGraphPaging_IsFalse()
    {
        // Arrange
        using var context = CreateContext();

        // Act
        var supported = PostgresGraphWorkspaceDialect.Instance.SupportsLongOffsets(context);

        // Assert
        Assert.False(supported);
    }

    /// <summary>With the qualified native graph paging compilation, PostgreSQL long offsets are supported.</summary>
    [Fact]
    public void SupportsLongOffsets_QualifiedGraphPaging_IsTrue()
    {
        // Arrange
        using var context = new DbContext(
            new DbContextOptionsBuilder().UseNpgsql(
                    "Host=127.0.0.1;Database=GraphAcceptance",
                    provider => provider.UseGraphs())
                .Options);

        // Act
        var supported = PostgresGraphWorkspaceDialect.Instance.SupportsLongOffsets(context);

        // Assert
        Assert.True(supported);
    }

    private static GraphNativeValueFacts Coordinate(
        string storeType,
        int? maxLength
    )
    {
        using var context = CreateContext();
        var mapping = context
            .GetService<IRelationalTypeMappingSource>()
            .FindMapping(storeType)!;

        return new GraphNativeValueFacts(
            storeType,
            mapping.ClrType,
            maxLength,
            null,
            null,
            null,
            null,
            null)
        {
            Mapping = mapping,
        };
    }

    private static DbContext CreateContext() => new(
        new DbContextOptionsBuilder().UseNpgsql("Host=127.0.0.1;Database=GraphAcceptance")
            .Options);
}
