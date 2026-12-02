namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphPagePositionTests
{
    [Fact]
    public void GraphPagePosition_ProofFreeFixedInstancePositionBinding_UsesItsClosedLiteralWithoutNativeProofFacts()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<BindingHost>()
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<FixedBindingEdge>()
                .UseStorageEngine("InnoDB")
                .HasKey(row => new
                {
                    row.From,
                    row.To,
                });

            model.HasGraph<FixedBindingGraph>(graph =>
            {
                graph
                    .IsDirected()
                    .FixedInstance(7);

                graph.Nodes<BindingHost>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<FixedBindingEdge>(edge => edge
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To));
            });
        });

        var descriptor = OfflineModelFixture.Descriptor<FixedBindingGraph>(context);
        var query = context
            .Graph<FixedBindingGraph>()
            .InGraph(7)
            .Structural()
            .Nodes;

        // Act
        var binding = query.Plan.RootPositionBinding;

        // Assert
        Assert.Null(descriptor.NativeFacts?.FixedInstanceKey);
        Assert.NotEmpty(binding);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
