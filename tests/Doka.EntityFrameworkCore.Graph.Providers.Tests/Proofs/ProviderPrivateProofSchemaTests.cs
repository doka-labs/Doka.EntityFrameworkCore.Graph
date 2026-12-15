namespace Doka.Graph.Providers.Tests;

/// <summary>Creates private proof storage whose graph addresses Graph writes explicitly.</summary>
public sealed class ProviderPrivateProofSchemaTests
{
    /// <summary>The instance proof address is an ordinary column, never a native identity.</summary>
    [Theory]
    [InlineData("sqlserver", "[GraphAddress0]")]
    [InlineData("postgres", "\"GraphAddress0\"")]
    [InlineData("sqlite", "\"GraphAddress0\"")]
    public void GenerateCreateScript_InstanceProofAddress_IsNoIdentityColumn(
        string provider,
        string column
    )
    {
        // Arrange
        var options = new DbContextOptionsBuilder<ProviderContext>();
        _ = provider switch
        {
            "sqlserver" => options.UseSqlServer("Server=offline;Database=GraphProofs", native => native.UseGraphs()),
            "postgres" => options.UseNpgsql("Host=offline;Database=GraphProofs", native => native.UseGraphs()),
            _ => options.UseSqlite("Data Source=:memory:", native => native.UseGraphs()),
        };

        using var host = new ProviderContext(options.Options);

        // Act
        var script = host.Database.GenerateCreateScript();

        // Assert
        var table = script[script.IndexOf("ProviderGraphProofs", StringComparison.Ordinal)..];
        var address = Assert.Single(
            table
                .Split('\n')
                .Take(4),
            line => line.Contains(column, StringComparison.Ordinal));

        Assert.DoesNotContain("IDENTITY", address, StringComparison.Ordinal);
        Assert.DoesNotContain("AUTOINCREMENT", address, StringComparison.Ordinal);
    }
}
