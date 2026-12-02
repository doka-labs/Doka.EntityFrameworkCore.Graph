namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofIndexTests
{
    /// <summary>Installs the missing dependency path without manufacturing uniqueness or a relationship.</summary>
    [Theory]
    [InlineData("missing")]
    [InlineData("shadow")]
    [InlineData("unrelated")]
    [InlineData("converted")]
    public void GetService_DependencyDomain_GetsANonuniqueFullPrefix(
        string mode
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, mode));

        // Act
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var rule = design.FindEntityType(typeof(Rule))!;
        var domain = rule.FindProperty(
            mode is "shadow"
                ? "ShadowScope"
                : nameof(Rule.ScopeId))!;

        var paths = rule
            .GetIndexes()
            .Where(index => index.Properties[0] == domain)
            .ToArray();

        var unrelated = rule
            .GetIndexes()
            .FirstOrDefault(index => index.GetDatabaseName() == "HostUnrelated");

        var foreignKeys = rule
            .GetForeignKeys()
            .ToArray();

        // Assert
        var path = Assert.Single(paths);
        Assert.False(path.IsUnique);
        Assert.Equal([domain], path.Properties);
        Assert.StartsWith(
            "DGIX_",
            path
                .GetDatabaseName());

        Assert.Equal(mode is "shadow", domain.IsShadowProperty());
        Assert.Equal(
            mode is "converted",
            domain.GetTypeMapping()
                .Converter is not null);

        Assert.Equal(mode is "unrelated", unrelated is not null);
        Assert.Empty(foreignKeys);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
