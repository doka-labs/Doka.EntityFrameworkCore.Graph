namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies how each server family receives the sort setting for exactly one statement.</summary>
public sealed class MySqlGraphExactSortTests
{
    [Theory]
    [InlineData("INSERT INTO t SELECT 1", "SET STATEMENT max_sort_length=65535 FOR INSERT INTO t SELECT 1")]
    [InlineData("BEGIN NOT ATOMIC\nEND", "SET STATEMENT max_sort_length=65535 FOR BEGIN NOT ATOMIC\nEND")]
    public void Apply_MariaDb_PrefixesTheCompleteStatement(
        string statement,
        string expected
    )
    {
        // Arrange
        const bool mariaDb = true;

        // Act
        var applied = MySqlGraphExactSort.Apply(statement, mariaDb);

        // Assert
        Assert.Equal(expected, applied);
    }

    [Theory]
    [InlineData("INSERT INTO t SELECT 1", "INSERT /*+ SET_VAR(max_sort_length=65535) */ INTO t SELECT 1")]
    [InlineData("SELECT a\nFROM t", "SELECT /*+ SET_VAR(max_sort_length=65535) */ a\nFROM t")]
    public void Apply_MySql_AddsTheHintAfterTheFirstKeyword(
        string statement,
        string expected
    )
    {
        // Arrange
        const bool mariaDb = false;

        // Act
        var applied = MySqlGraphExactSort.Apply(statement, mariaDb);

        // Assert
        Assert.Equal(expected, applied);
    }

    [Fact]
    public void Apply_MariaDbWithAnotherSetting_CombinesBothInOnePrefix()
    {
        // Arrange
        const string setting = "optimizer_switch='semijoin=off'";

        // Act
        var applied = MySqlGraphExactSort.Apply("SELECT 1", mariaDb: true, setting);

        // Assert
        Assert.Equal("SET STATEMENT optimizer_switch='semijoin=off', max_sort_length=65535 FOR SELECT 1", applied);
    }

    [Fact]
    public void Apply_UnmarkedCommand_LeavesTheHostQueryUntouched()
    {
        // Arrange
        const string sql = "-- application tag\n\nSELECT 1";
        using var context = new DbContext(
            new DbContextOptionsBuilder().UseMySql(
                    "Server=127.0.0.1;Database=ExactSort;",
                    MySqlServerVersion.MariaDb(new Version(12, 3, 4)))
                .Options);

        using var command = new MySqlCommand(sql);

        // Act
        MySqlGraphExactSortInterceptor.Apply(command, context);

        // Assert
        Assert.Equal(sql, command.CommandText);
    }

    [Theory]
    [InlineData("-- host\n-- doka-graph-exact-sort\n\nSELECT 1")]
    [InlineData("-- doka-graph-exact-sort\n-- host\n\nSELECT 1")]
    public void Apply_MarkerBesideAHostTag_KeepsTheHostTag(
        string sql
    )
    {
        // Arrange
        using var context = new DbContext(
            new DbContextOptionsBuilder().UseMySql(
                    "Server=127.0.0.1;Database=ExactSort;",
                    MySqlServerVersion.MySql(new Version(8, 4, 0)))
                .Options);

        using var command = new MySqlCommand(sql);

        // Act
        MySqlGraphExactSortInterceptor.Apply(command, context);

        // Assert
        Assert.Equal("-- host\n\nSELECT /*+ SET_VAR(max_sort_length=65535) */ 1", command.CommandText);
    }

    [Theory]
    [InlineData(true, "SET STATEMENT max_sort_length=65535 FOR SELECT 1")]
    [InlineData(false, "SELECT /*+ SET_VAR(max_sort_length=65535) */ 1")]
    public void Apply_MarkedCommand_ReplacesTheMarkerWithTheSetting(
        bool mariaDb,
        string expected
    )
    {
        // Arrange
        var version = mariaDb
            ? MySqlServerVersion.MariaDb(new Version(12, 3, 4))
            : MySqlServerVersion.MySql(new Version(8, 4, 0));

        using var context = new DbContext(
            new DbContextOptionsBuilder().UseMySql("Server=127.0.0.1;Database=ExactSort;", version)
                .Options);

        using var command = new MySqlCommand("-- doka-graph-exact-sort\n\nSELECT 1");

        // Act
        MySqlGraphExactSortInterceptor.Apply(command, context);

        // Assert
        Assert.Equal(expected, command.CommandText);
    }
}
