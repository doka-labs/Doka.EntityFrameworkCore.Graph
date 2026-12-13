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

    /// <summary>Both ordinary and generated pages bind each physical key in its native order.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadPageSql_CompositeKey_BindsAllOwnersInOneOrderedLock(
        bool generated
    )
    {
        // Arrange
        using var host = new PageContext();
        using var command = new NpgsqlCommand();
        var table = new GraphRelationalMutationTable(
            host.Model.FindEntityType("Owners")!,
            host.GetService<ISqlGenerationHelper>());

        // WHY: Generated pages have an additional attribution slot before the mapped values.
        IReadOnlyList<object?[]> rows = generated
            ?
            [
                [9L, 3L, 7L],
                [8L, 4L, 7L],
            ]
            :
            [
                [3L, 7L],
                [4L, 7L],
            ];

        // Act
        var sql = PostgresGraphMutationDialect.ReadPageSql(
            command,
            table,
            [table.Locator[1], table.Locator[0]],
            rows);

        // Assert
        Assert.Contains("VALUES (0, @dg0, @dg1), (1, @dg2, @dg3)", sql, StringComparison.Ordinal);
        Assert.Contains("ORDER BY probe.column1 FOR KEY SHARE OF \"owner\"", sql, StringComparison.Ordinal);
        Assert.Equal(4, command.Parameters.Count);
        Assert.Equal(7L, command.Parameters[0].Value);
        Assert.Equal(3L, command.Parameters[1].Value);
        Assert.Equal(7L, command.Parameters[2].Value);
        Assert.Equal(4L, command.Parameters[3].Value);
    }

    /// <summary>A partial locator must not broaden a page lock to every owner of a tenant.</summary>
    [Fact]
    public void ReadPageSql_MissingKeyComponent_RejectsIncompleteLocator()
    {
        // Arrange
        using var host = new PageContext();
        using var command = new NpgsqlCommand();
        var table = new GraphRelationalMutationTable(
            host.Model.FindEntityType("Owners")!,
            host.GetService<ISqlGenerationHelper>());

        // Act
        // WHY: Record.Exception consumes the command synchronously before its owner disposes it.
        // ReSharper disable once AccessToDisposedClosure
        var failure = Record.Exception(() => PostgresGraphMutationDialect.ReadPageSql(
            command,
            table,
            [table.Locator[0]],
            [[7L]]));

        // Assert
        Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Empty(command.Parameters);
    }

    private sealed class PageContext : DbContext
    {
        /// <inheritdoc />
        protected override void OnConfiguring(
            DbContextOptionsBuilder optionsBuilder
        ) => optionsBuilder.UseNpgsql("Host=db.example;Database=page");

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            var owner = modelBuilder.SharedTypeEntity<Dictionary<string, object>>("Owners");
            owner.IndexerProperty<long>("Tenant");
            owner.IndexerProperty<long>("Id");
            owner.HasKey("Tenant", "Id");
        }
    }
}
