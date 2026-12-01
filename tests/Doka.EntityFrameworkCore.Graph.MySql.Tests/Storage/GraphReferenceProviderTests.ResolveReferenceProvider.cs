namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReferenceProviderTests
{
    [Theory]
    [InlineData("wrong-type")]
    [InlineData("wrong-provider")]
    [InlineData("unselected")]
    public void ResolveReferenceProvider_ResolvedNativeReferenceServices_MustMatchBothSelectedTypeAndProvider(
        string kind
    )
    {
        // Arrange
        using var context = GraphReferenceTestContexts.Create();
        var original = context
            .GetService<IDbContextOptions>()
            .FindExtension<GraphOptionsExtension>()!;

        var extension = kind switch
        {
            "unselected" => new GraphOptionsExtension(original.ProviderPolicyType),
            "wrong-provider" => new GraphOptionsExtension(
                original.ProviderPolicyType,
                referenceProviderType: typeof(ForeignGraphReferenceProvider)),
            _ => original,
        };

        GraphReferenceProvider[] providers = [new ForeignGraphReferenceProvider()];

        // Act
        var error = Assert.Throws<InvalidOperationException>(() =>
            extension.ResolveReferenceProvider(providers, "Doka.EntityFrameworkCore.MySql"));

        // Assert
        Assert.Contains("provider", error.Message, StringComparison.Ordinal);
    }
}
