namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Single_GlobalPrivateProofDomain_CoversEveryQualifiedInstanceLiteralBranch(
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var baseline = fixture.Create(model => ConfigureSplitInstances(model, reverse, globalProof: false));
        using var context = fixture.Create(model => ConfigureSplitInstances(model, reverse, globalProof: true));

        // Act
        var control = GraphModelMapping
            .GetHostProofIndex(baseline.Model)
            .Definitions
            .Single();

        var definition = GraphModelMapping
            .GetHostProofIndex(context.Model)
            .Definitions
            .Single();

        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var global = design
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "SplitInstanceProofs");

        var local = design
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "SplitSourceAProofs");

        var globalSql = string.Join(
            " AND ",
            global
                .GetCheckConstraints()
                .Select(check => $$"""({{check.Sql}})"""));

        var localSql = string.Join(
            " AND ",
            local
                .GetCheckConstraints()
                .Select(check => $$"""({{check.Sql}})"""));

        // Assert
        Assert.Equal(2, control.Sources.Count(source => source.Kind is GraphSourceKind.Instance));
        Assert.Equal(
            new byte[] { 0, 1 },
            control
                .Sources
                .Where(source => source.Kind is GraphSourceKind.Instance)
                .Select(source => (byte)source.GraphKey!.Components[0].Literal!.Value!)
                .Order());

        Assert.Equal(2, definition.Sources.Count(source => source.Kind is GraphSourceKind.Instance));
        Assert.Equal(
            s_namesGraphAddress0GraphAddress1,
            global.FindPrimaryKey()!.Properties
                .Select(property => property.Name));

        Assert.Equal(
            new[] { typeof(byte), typeof(long) },
            global.FindPrimaryKey()!.Properties
                .Select(property => property.ClrType));

        Assert.Empty(global.GetForeignKeys());
        Assert.Equal(
            typeof(SplitScopeA),
            Assert.Single(local.GetForeignKeys())
                .PrincipalEntityType.ClrType);

        Assert.Contains("GraphAddress0", localSql, StringComparison.Ordinal);
        Assert.Contains(" = 0", localSql, StringComparison.Ordinal);
        Assert.DoesNotContain(" = 1", localSql, StringComparison.Ordinal);
        Assert.Null(design.FindEntityType(typeof(SplitScopeA))!.FindProperty("Kind"));
        Assert.Null(design.FindEntityType(typeof(SplitScopeB))!.FindProperty("Kind"));
        Assert.Contains("GraphAddress0", globalSql, StringComparison.Ordinal);
        Assert.Contains(" = 0", globalSql, StringComparison.Ordinal);
        Assert.Contains(" = 1", globalSql, StringComparison.Ordinal);
        Assert.Contains(" OR ", globalSql, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
