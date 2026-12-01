namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostReadProofMappingTests
{
    /// <summary>Keeps the published reverse map and coverage collections immutable.</summary>
    [Fact]
    public void Clear_PublishedCoverageAnd_ReverseBindingsExposeNoMutableCollections()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model));
        var definition = Assert.Single(
            GraphModelMapping.GetHostProofIndex(context.Model)
                .Definitions);

        var proof = Assert.Single(definition.HostReadProofs);
        var binding = Assert.Single(
            GraphModelMapping
                .GetHostProofIndex(context.Model)
                .Find(context.Model.FindEntityType(typeof(CoverageRule))!)!.DomainBindings);

        // Act
        var proofMutation =
            Record.Exception(() => ((IList<GraphHostReadProofDescriptor>)definition.HostReadProofs).Clear());

        var pathMutation = Record.Exception(() => ((IList<string>)proof.SourcePaths).Clear());
        var slotMutation = Record.Exception(() => ((IDictionary<IProperty, IProperty>)binding.Properties).Clear());

        // Assert
        Assert.IsType<NotSupportedException>(proofMutation);
        Assert.IsType<NotSupportedException>(pathMutation);
        Assert.IsType<NotSupportedException>(slotMutation);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
