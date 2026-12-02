namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Separates native feature minima from the independently executed server-image matrix.</summary>
public sealed class GraphServerCapabilityTests
{
    /// <summary>Patch and branch updates retain features; actual diagnostic-fix boundaries remain enforced.</summary>
    [Theory]
    [InlineData("10.11.4-MariaDB", true, false, true)]
    [InlineData("10.11.5-MariaDB", true, true, true)]
    [InlineData("10.11.99-MariaDB-ubuntu", true, true, true)]
    [InlineData("5.5.5-10.11.99-MariaDB", true, true, true)]
    [InlineData("11.0.2-MariaDB", true, false, true)]
    [InlineData("11.0.3-MariaDB", true, true, true)]
    [InlineData("11.3.0-MariaDB", true, true, true)]
    [InlineData("11.5.7-MariaDB", true, true, true)]
    [InlineData("12.4.8-MariaDB", true, true, true)]
    [InlineData("13.1.0-MariaDB", true, true, true)]
    [InlineData("10.10.99-MariaDB", false, false, false)]
    [InlineData("8.3.99", false, false, false)]
    [InlineData("8.4.0", true, true, false)]
    [InlineData("8.4.99-commercial", true, true, false)]
    [InlineData("8.5.0", true, true, false)]
    [InlineData("9.1.2", true, true, false)]
    [InlineData("9.8.0", true, true, false)]
    [InlineData("10.0.0", true, true, false)]
    [InlineData("unparsed-MariaDB", false, false, false)]
    [InlineData("unknown-9.7.4", false, false, false)]
    [InlineData("", false, false, false)]
    public void FromVersion_NativeFeatures_DoNotDependOnTheTestImageCatalog(
        string version,
        bool baseline,
        bool recursiveDiagnostics,
        bool mariaDbNativeInputs
    )
    {
        // Arrange
        var actualVersion = version;

        // Act
        var capabilities = MySqlGraphServerCapabilities.FromVersion(actualVersion);

        // Assert
        Assert.Equal(baseline, capabilities.HasSupportedBaseline);
        Assert.Equal(recursiveDiagnostics, capabilities.HasCompleteRecursiveDiagnostics);
        Assert.Equal(mariaDbNativeInputs, capabilities.SupportsNativeInputDictionary);
        Assert.Equal(mariaDbNativeInputs, capabilities.HasTemporaryStatusColumn);
        Assert.Equal(version.Contains("MariaDB", StringComparison.OrdinalIgnoreCase), capabilities.IsMariaDb);
    }

    /// <summary>Only MySQL from 9.6 hands foreign keys to the SQL layer by default; MariaDB never does.</summary>
    [Theory]
    [InlineData("8.4.0", false)]
    [InlineData("9.5.99", false)]
    [InlineData("9.6.0", true)]
    [InlineData("9.7.4", true)]
    [InlineData("10.0.0", true)]
    [InlineData("12.4.8-MariaDB", false)]
    [InlineData("13.1.0-MariaDB", false)]
    [InlineData("unknown-9.7.4", false)]
    [InlineData("", false)]
    public void FromVersion_ForeignKeyHandling_FollowsTheMySqlSqlLayerBoundary(
        string version,
        bool expected
    )
    {
        // Arrange
        var actualVersion = version;

        // Act
        var capabilities = MySqlGraphServerCapabilities.FromVersion(actualVersion);

        // Assert
        Assert.Equal(expected, capabilities.HasSqlLayerForeignKeys);
    }
}
