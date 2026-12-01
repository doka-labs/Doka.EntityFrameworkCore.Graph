namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Qualifies only exact Npgsql command and parameter types for protected Host saves.</summary>
public sealed class PostgresGraphHostProofRegistrationTests
{
    /// <summary>The plain and the generic Npgsql parameter are native; derived and foreign parameters are not.</summary>
    [Theory]
    [InlineData("plain", true)]
    [InlineData("generic", true)]
    [InlineData("derived", false)]
    [InlineData("foreign", false)]
    public void IsNativeParameter_ParameterType_AcceptsOnlyExactNpgsqlParameters(
        string shape,
        bool expected
    )
    {
        // Arrange
        var platform = new PostgresGraphHostProofRegistration.Platform();
        DbParameter parameter = shape switch
        {
            "plain" => new NpgsqlParameter("value", 1),
            "generic" => new NpgsqlParameter<int>("value", 1),
            "derived" => new DerivedParameter(),
            _ => new SqliteParameter("value", 1),
        };

        // Act
        var native = platform.IsNativeParameter(parameter);

        // Assert
        Assert.Equal(expected, native);
    }

    /// <summary>Only the exact Npgsql command is a native command.</summary>
    [Fact]
    public void IsNativeCommand_ForeignCommand_IsNotNative()
    {
        // Arrange
        var platform = new PostgresGraphHostProofRegistration.Platform();
        using var native = new NpgsqlCommand();
        using var foreign = new SqliteCommand();

        // Act
        var accepted = platform.IsNativeCommand(native);
        var rejected = platform.IsNativeCommand(foreign);

        // Assert
        Assert.True(accepted);
        Assert.False(rejected);
    }

    private sealed class DerivedParameter : NpgsqlParameter;
}
