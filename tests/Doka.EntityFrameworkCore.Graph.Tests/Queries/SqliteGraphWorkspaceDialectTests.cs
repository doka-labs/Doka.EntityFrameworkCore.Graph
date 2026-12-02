namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Qualifies SQLite lookup widths, collation clauses and long offset support.</summary>
public sealed class SqliteGraphWorkspaceDialectTests
{
    /// <summary>A lookup needs at least one and at most SQLite's default 2000 indexable coordinates.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2000, true)]
    [InlineData(2001, false)]
    public void CanIndexLookup_CoordinateCount_IsBoundedByTheIndexWidth(
        int count,
        bool expected
    )
    {
        // Arrange
        using var context = CreateContext();
        var mapping = context
            .GetService<IRelationalTypeMappingSource>()
            .FindMapping(typeof(long))!;

        var coordinates = Enumerable
            .Range(0, count)
            .Select(_ => new GraphNativeValueFacts(
                "INTEGER",
                typeof(long),
                null,
                null,
                null,
                null,
                null,
                null)
            {
                Mapping = mapping,
            })
            .ToArray();

        // Act
        var indexable = SqliteGraphWorkspaceDialect.Instance.CanIndexLookup(coordinates);

        // Assert
        Assert.Equal(expected, indexable);
    }

    /// <summary>A declared collation becomes a delimited COLLATE clause; no collation adds nothing.</summary>
    [Theory]
    [InlineData("NOCASE", " COLLATE \"NOCASE\"")]
    [InlineData(null, "")]
    public void CollationSql_DeclaredCollation_IsDelimitedOrOmitted(
        string? collation,
        string expected
    )
    {
        // Arrange
        using var context = CreateContext();
        var value = new GraphNativeValueFacts(
            "TEXT",
            typeof(string),
            null,
            null,
            null,
            null,
            collation,
            null);

        // Act
        var sql = SqliteGraphWorkspaceDialect.Instance.CollationSql(value, context.GetService<ISqlGenerationHelper>());

        // Assert
        Assert.Equal(expected, sql);
    }

    /// <summary>Without graph paging compilation, SQLite long offsets are not claimed.</summary>
    [Fact]
    public void SupportsLongOffsets_WithoutGraphPaging_IsFalse()
    {
        // Arrange
        using var context = CreateContext();

        // Act
        var supported = SqliteGraphWorkspaceDialect.Instance.SupportsLongOffsets(context);

        // Assert
        Assert.False(supported);
    }

    /// <summary>With the qualified native graph paging compilation, SQLite long offsets are supported.</summary>
    [Fact]
    public void SupportsLongOffsets_QualifiedGraphPaging_IsTrue()
    {
        // Arrange
        using var context = new DbContext(
            new DbContextOptionsBuilder()
                .UseSqlite("Data Source=:memory:", provider => provider.UseGraphs())
                .Options);

        // Act
        var supported = SqliteGraphWorkspaceDialect.Instance.SupportsLongOffsets(context);

        // Assert
        Assert.True(supported);
    }

    private static DbContext CreateContext() => new(
        new DbContextOptionsBuilder()
            .UseSqlite("Data Source=:memory:")
            .Options);
}
