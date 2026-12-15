namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderOnlineRebuildTests
{
    /// <summary>SQL Server stores every 32-byte digest and token column with a fixed indexable width.</summary>
    [Theory]
    [InlineData("ShapeDigest")]
    [InlineData("ActiveShape")]
    [InlineData("TargetShape")]
    [InlineData("OnlineToken")]
    public void GenerateCreateScript_SqlServerDigestColumns_UseFixedBinary32(
        string column
    )
    {
        // Arrange
        using var context = new OnlineContext(
            new DbContextOptionsBuilder<OnlineContext>().UseSqlServer(
                    "Server=offline;Database=GraphShape",
                    provider => provider.UseGraphs())
                .Options);

        // Act
        var script = context.Database.GenerateCreateScript();

        // Assert
        Assert.Contains("[" + column + "] binary(32)", script, StringComparison.Ordinal);
        Assert.DoesNotContain("[" + column + "] varbinary", script, StringComparison.Ordinal);
    }
}
