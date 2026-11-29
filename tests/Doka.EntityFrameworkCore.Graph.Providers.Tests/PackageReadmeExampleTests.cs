namespace Doka.Graph.Providers.Tests;

/// <summary>Runs the registration examples of the provider package READMEs.</summary>
public sealed class PackageReadmeExampleTests
{
    /// <summary>The PostgreSQL example registers the Graph options extension.</summary>
    [Fact]
    public void PostgreSql_ConnectionString_RegistersGraph()
    {
        // Arrange
        const string connectionString = "Host=localhost;Database=family";

        // Act
        var options = PackageReadmeExamples.PostgreSql(connectionString);

        // Assert
        AssertGraphRegistered(options);
    }

    /// <summary>The SQLite example registers the Graph options extension.</summary>
    [Fact]
    public void Sqlite_ConnectionString_RegistersGraph()
    {
        // Arrange
        const string connectionString = "Data Source=family.db";

        // Act
        var options = PackageReadmeExamples.Sqlite(connectionString);

        // Assert
        AssertGraphRegistered(options);
    }

    /// <summary>The SQL Server example registers the Graph options extension.</summary>
    [Fact]
    public void SqlServer_ConnectionString_RegistersGraph()
    {
        // Arrange
        const string connectionString = "Server=localhost;Database=family";

        // Act
        var options = PackageReadmeExamples.SqlServer(connectionString);

        // Assert
        AssertGraphRegistered(options);
    }

    /// <summary>Options without the Graph registration contain no Graph options extension.</summary>
    [Fact]
    public void Sqlite_WithoutUseGraphs_RegistersNoGraph()
    {
        // Arrange
        const string connectionString = "Data Source=family.db";

        // Act
        var options = new DbContextOptionsBuilder<FamilyTreeContext>()
            .UseSqlite(connectionString)
            .Options;

        // Assert
        Assert.DoesNotContain(
            options.Extensions,
            extension => extension.GetType()
                    .Assembly
                == typeof(GraphOptionsBuilder).Assembly);
    }

    private static void AssertGraphRegistered(
        DbContextOptions options
    ) => Assert.Contains(
        options.Extensions,
        extension => extension.GetType()
                .Assembly
            == typeof(GraphOptionsBuilder).Assembly);
}
