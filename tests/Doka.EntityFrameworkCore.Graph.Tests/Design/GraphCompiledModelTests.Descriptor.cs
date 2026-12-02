namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphCompiledModelTests
{
    [Fact]
    public void Descriptor_PureReferenceComparisonDeclarations_DoNotChangeThePersistentAdjacencyLayout()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var plain = fixture.Create(model => GraphReferenceBindingTests.ConfigureText(model, false, true));
        using var declared = fixture.Create(model => GraphReferenceBindingTests.ConfigureText(model, true, true));

        // Act
        var original = OfflineModelFixture.Descriptor<GraphReferenceBindingTests.TextReferenceGraph>(plain)
            .StorageShape;

        var actual = OfflineModelFixture.Descriptor<GraphReferenceBindingTests.TextReferenceGraph>(declared)
            .StorageShape;

        // Assert
        Assert.NotNull(original);
        Assert.Equal(original, actual);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
