namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofIndexTests
{
    /// <summary>Reuses a longer qualified Host path and preserves its ownership and declaration.</summary>
    [Fact]
    public void FindEntityType_ExistingLongerHostDomainIndex_IsReusedWithoutARedundantGraphIndex()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, "existing"));

        // Act
        var rule = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(Rule))!;

        var paths = rule
            .GetIndexes()
            .ToArray();

        // Assert
        var path = Assert.Single(paths);
        Assert.Equal(
            "HostDomain",
            path
                .GetDatabaseName());

        Assert.Equal(
            [nameof(Rule.ScopeId), nameof(Rule.Id)],
            path
                .Properties
                .Select(property => property.Name));

        Assert.False(path.IsUnique);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Fixed all-row domains keep the existing complete primary path without an empty index.</summary>
    [Fact]
    public void FindEntityType_FixedDependency_ReusesItsCompletePhysicalPrimaryLocator()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, "fixed"));

        // Act
        var rule = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(Rule))!;

        var proof = GraphModelMapping
            .GetHostProofIndex(context.Model)
            .Definitions[0]
            .HostReadProofs[0];

        // Assert
        Assert.Empty(proof.Dependencies[0].DomainKey.Properties);
        Assert.Equal([nameof(Rule.Id)], rule.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Empty(rule.GetIndexes());
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Equality guards reuse either complete leading-column order and retain ordinary ordered paths.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FindEntityType_CompositeDomain_ReusesAQualifiedPermutationOfTheHostPrefix(
        bool reverse
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => ConfigureComposite(model, reverse));

        // Act
        var rule = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(CompositeRule))!;

        var indexes = rule
            .GetIndexes()
            .ToArray();

        var declared = indexes.SingleOrDefault(index => index.GetDatabaseName() == "HostCompositeDomain");

        // Assert
        Assert.Single(indexes);
        Assert.NotNull(declared);
        Assert.Equal(
            reverse
                ? [nameof(CompositeRule.ScopeId), nameof(CompositeRule.TenantId), nameof(CompositeRule.Id)]
                : new[] { nameof(CompositeRule.TenantId), nameof(CompositeRule.ScopeId), nameof(CompositeRule.Id) },
            declared.Properties.Select(property => property.Name));

        Assert.False(declared.IsUnique);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
