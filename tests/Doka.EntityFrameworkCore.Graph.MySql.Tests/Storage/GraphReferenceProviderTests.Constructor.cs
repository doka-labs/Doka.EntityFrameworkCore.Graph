namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReferenceProviderTests
{
    [Fact]
    public void Constructor_OpenGenericProviderType_IsNotAConcreteSingletonImplementation()
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        var original = context
            .GetService<IDbContextOptions>()
            .FindExtension<GraphOptionsExtension>()!;

        // Act
        var error = Assert.Throws<ArgumentException>(() => new GraphOptionsExtension(
            original.ProviderPolicyType,
            referenceProviderType: typeof(GenericReferenceProvider<>)));

        // Assert
        Assert.Equal("referenceProviderType", error.ParamName);
    }
}
