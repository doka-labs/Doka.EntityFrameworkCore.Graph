namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRegistrationAcceptanceTests
{
    [Fact]
    public void ToQueryString_OrdinaryHost_FiltersUseCurrentTenantEvenWhenGraphDescriptorsAreShared()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var first = fixture.Create(MappingDefinitions.ConfigureBasic, hostFilters: true);
        first.TenantId = 101;

        using var second = fixture.Create(MappingDefinitions.ConfigureBasic, hostFilters: true, model: first.Model);
        second.TenantId = 202;

        // Act
        var firstSql = first
            .Set<BasicNode>()
            .ToQueryString();

        var secondSql = second
            .Set<BasicNode>()
            .ToQueryString();

        var firstDescriptor = OfflineModelFixture.Descriptor<BasicGraph>(first);
        var secondDescriptor = OfflineModelFixture.Descriptor<BasicGraph>(second);

        // Assert
        Assert.Same(first.Model, second.Model);
        Assert.Same(firstDescriptor, secondDescriptor);
        Assert.Contains("101", firstSql, StringComparison.Ordinal);
        Assert.Contains("202", secondSql, StringComparison.Ordinal);
        Assert.NotEqual(firstSql, secondSql);
    }
}
