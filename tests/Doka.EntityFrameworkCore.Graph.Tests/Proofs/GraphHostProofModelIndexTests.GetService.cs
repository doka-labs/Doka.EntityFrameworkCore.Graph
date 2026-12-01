namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
    [Theory]
    [InlineData("duplicate", false)]
    [InlineData("duplicate", true)]
    [InlineData("allmapped", false)]
    [InlineData("allmapped", true)]
    [InlineData("correlated", false)]
    [InlineData("correlated", true)]
    [InlineData("mixed", false)]
    [InlineData("mixed", true)]
    public void GetService_FamilyPredicates_PreserveFullBranchesAndGenuineMappedAlternatives(
        string variant,
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureFamilyVariant(model, variant, reverse));

        // Act
        var design = context.GetService<IDesignTimeModel>()
            .Model;

        var proof = design
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "SplitInstanceProofs");

        var checks = proof
            .GetCheckConstraints()
            .Select(check => check.Sql)
            .ToArray();

        var parts = checks
            .SelectMany(sql => sql.Split(" OR "))
            .ToArray();

        // Assert
        if (variant is "allmapped")
        {
            Assert.Empty(checks);
        }
        else
        {
            Assert.Single(checks);
            Assert.Equal(2, parts.Length);

            if (variant is "correlated")
            {
                Assert.Single(
                    parts,
                    part => part.Contains("`GraphAddress0` = 0", StringComparison.Ordinal)
                        && part.Contains("`GraphAddress1` = 1", StringComparison.Ordinal));

                Assert.Single(
                    parts,
                    part => part.Contains("`GraphAddress0` = 1", StringComparison.Ordinal)
                        && part.Contains("`GraphAddress1` = 0", StringComparison.Ordinal));
            }
            else if (variant is "mixed")
            {
                Assert.Single(
                    parts,
                    part => part.Contains("`GraphAddress0` = 0", StringComparison.Ordinal)
                        && !part.Contains("GraphAddress1", StringComparison.Ordinal));

                Assert.Single(
                    parts,
                    part => part.Contains("`GraphAddress1` = 0", StringComparison.Ordinal)
                        && !part.Contains("GraphAddress0", StringComparison.Ordinal));
            }
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
