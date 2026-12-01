namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphHostProofModelIndexTests
{
    [Fact]
    public void ReadAccessTypes_PublishedInventoryAndSelectedFootprints_ExposeOnlyReadOnlyCollections()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, "host"));

        // Act
        var types = GraphCompiledModelBindings.ReadAccessTypes(context.Model);
        var index = GraphModelMapping.GetHostProofIndex(context.Model);
        var node = index.Find(context.Model.FindEntityType(typeof(ProofNode))!)!;

        // Assert
        Assert.Equal(
            new[] { typeof(SelectedGraph), typeof(UnselectedGraph) }.OrderBy(
                type => type.FullName,
                StringComparer.Ordinal),
            types.OrderBy(type => type.FullName, StringComparer.Ordinal));

        Assert.Throws<NotSupportedException>(() => ((IList<Type>)types)[0] = typeof(ForeignGraph));
        Assert.Throws<NotSupportedException>(() => ((IList<GraphModelDescriptor>)index.Definitions).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<GraphHostProofEntitySelection>)index.Entities).Clear());
        Assert.Throws<NotSupportedException>(() =>
            ((IList<GraphHostProofPropertySelection>)node.GeneratedOutputs).Clear());

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
