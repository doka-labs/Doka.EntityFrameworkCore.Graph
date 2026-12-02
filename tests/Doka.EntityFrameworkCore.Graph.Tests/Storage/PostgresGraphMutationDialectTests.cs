namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Composes PostgreSQL native writer statements for supplied and default-only rows.</summary>
public sealed class PostgresGraphMutationDialectTests
{
    /// <summary>A row without supplied columns inserts its defaults and still returns the requested columns.</summary>
    [Fact]
    public void InsertReturningSql_NoSuppliedColumns_InsertsDefaultValues()
    {
        // Arrange
        var dialect = PostgresGraphMutationDialect.Instance;

        // Act
        var sql = dialect.InsertReturningSql("\"Nodes\"", [], [], [("\"Id\"", "bigint")]);

        // Assert
        Assert.Equal("INSERT INTO \"Nodes\" DEFAULT VALUES RETURNING \"Id\"", sql);
    }

    /// <summary>Supplied columns are inserted with their parameter slots in the same order.</summary>
    [Fact]
    public void InsertReturningSql_SuppliedColumns_InsertsTheirSlots()
    {
        // Arrange
        var dialect = PostgresGraphMutationDialect.Instance;

        // Act
        var sql = dialect.InsertReturningSql(
            "\"Nodes\"",
            ["\"Code\"", "\"Name\""],
            ["@p0", "@p1"],
            [("\"Id\"", "bigint"), ("\"Code\"", "text")]);

        // Assert
        Assert.Equal(
            "INSERT INTO \"Nodes\" (\"Code\", \"Name\")\nVALUES (@p0, @p1) RETURNING \"Id\", \"Code\"",
            sql.ReplaceLineEndings("\n"));
    }
}
