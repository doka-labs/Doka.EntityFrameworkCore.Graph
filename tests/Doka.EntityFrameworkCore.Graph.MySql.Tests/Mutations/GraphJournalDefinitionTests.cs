using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks identifier admission, explicit DDL and context-local activation without a database.</summary>
public sealed class GraphJournalDefinitionTests
{
    [Theory]
    [InlineData("")]
    [InlineData("dbo.Edges")]
    [InlineData("Edges`")]
    [InlineData("Edges'")]
    [InlineData("Edges;")]
    [InlineData("doka_graph_capture")]
    [InlineData("doka_graph_changes")]
    [InlineData("members")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789abc")]
    public void Constructor_UnsafeOrAmbiguousTable_RejectsDefinition(
        string table
    )
    {
        // Arrange: The inline data supplies one independently unsafe or ambiguous table name.

        // Act
        var failure = Record.Exception(() => Definition(table));

        // Assert
        Assert.IsAssignableFrom<ArgumentException>(failure);
    }

    [Fact]
    public void InstallGraphJournal_ValidMapping_ValidatesBeforeCreatingObjects()
    {
        // Arrange
        var definition = Definition("Links");
        var builder = new MigrationBuilder("Doka.EntityFrameworkCore.MySql");

        // Act
        builder.InstallGraphJournal(definition);

        // Assert
        Assert.Equal(12, builder.Operations.Count);
        Assert.StartsWith("BEGIN NOT ATOMIC", definition.InstallSql[0]);
        Assert.Equal(
            definition.InstallSql,
            builder.Operations.Select(operation =>
                Assert.IsType<SqlOperation>(operation)
                    .Sql));
    }

    [Fact]
    public void RemoveGraphJournal_ValidMapping_RemovesTriggersBeforeStorage()
    {
        // Arrange
        var definition = Definition("Links");
        var builder = new MigrationBuilder("Doka.EntityFrameworkCore.MySql");

        // Act
        builder.RemoveGraphJournal(definition);

        // Assert
        Assert.Equal(11, builder.Operations.Count);
        Assert.All(definition.RemoveSql.Take(9), sql => Assert.StartsWith("DROP TRIGGER", sql));
        Assert.All(definition.RemoveSql.Skip(9), sql => Assert.StartsWith("DROP TABLE", sql));
    }

    [Fact]
    public void EnableGraphJournal_SharedOptions_DoesNotEnableAnotherContext()
    {
        // Arrange
        var options = new DbContextOptionsBuilder().Options;
        using var activated = new DbContext(options);
        using var other = new DbContext(options);
        var definition = Definition("Links");

        // Act
        activated.EnableGraphJournal(definition);

        // Assert
        Assert.Same(definition, MySqlGraphJournalDefinition.Find(activated));
        Assert.Null(MySqlGraphJournalDefinition.Find(other));
    }

    [Fact]
    public void EnableGraphJournal_PooledContext_RentalDoesNotInheritActivation()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<JournalContext>();
        options.UseMySql("Server=localhost", MySqlServerVersion.MariaDb(new Version(12, 3, 4)));
        var pool = new PooledDbContextFactory<JournalContext>(options.Options, 1);
        Guid firstId;

        using (var first = pool.CreateDbContext())
        {
            first.EnableGraphJournal(Definition("Links"));
            firstId = first.ContextId.InstanceId;
        }

        // Act
        using var next = pool.CreateDbContext();
        var activated = MySqlGraphJournalDefinition.Find(next);

        // Assert
        Assert.Equal(firstId, next.ContextId.InstanceId);
        Assert.Null(activated);
    }

    private static MySqlGraphJournalDefinition Definition(
        string table
    ) => new(
        "Inventories",
        "Id",
        "Members",
        "Inventory",
        "Id",
        table,
        "Inventory",
        "Source",
        "Target");

    private sealed class JournalContext : DbContext
    {
        public JournalContext(
            DbContextOptions<JournalContext> options
        ) : base(options) { }
    }
}
