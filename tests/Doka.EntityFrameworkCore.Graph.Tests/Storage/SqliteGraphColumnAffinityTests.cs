namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Derives SQLite column affinity with the documented ordered declared-type rules.</summary>
public sealed class SqliteGraphColumnAffinityTests
{
    /// <summary>Each rule applies in order, including the documented examples whose first match decides.</summary>
    [Theory]
    [InlineData("INTEGER", "sqlite:INTEGER")]
    [InlineData("unsigned big int", "sqlite:INTEGER")]
    [InlineData("CHARINT", "sqlite:INTEGER")]
    [InlineData("FLOATING POINT", "sqlite:INTEGER")]
    [InlineData("VARCHAR(255)", "sqlite:TEXT")]
    [InlineData("nchar(55)", "sqlite:TEXT")]
    [InlineData("CLOB", "sqlite:TEXT")]
    [InlineData("TEXT", "sqlite:TEXT")]
    [InlineData("BLOB", "sqlite:BLOB")]
    [InlineData("", "sqlite:BLOB")]
    [InlineData(null, "sqlite:BLOB")]
    [InlineData("REAL", "sqlite:REAL")]
    [InlineData("DOUBLE PRECISION", "sqlite:REAL")]
    [InlineData("float", "sqlite:REAL")]
    [InlineData("NUMERIC", "sqlite:NUMERIC")]
    [InlineData("DECIMAL(10,5)", "sqlite:NUMERIC")]
    [InlineData("STRING", "sqlite:NUMERIC")]
    public void Affinity_DeclaredType_FollowsTheOrderedSqliteRules(
        string? type,
        string expected
    )
    {
        // Arrange
        var declared = type;

        // Act
        var affinity = SqliteGraphReadPlatform.Affinity(declared);

        // Assert
        Assert.Equal(expected, affinity);
    }
}
