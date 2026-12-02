namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphSetCompositionTests
{
    [Fact]
    public void Binding_PositionBindingReadsOnlyDeclaredKey_CoordinatesAndIgnoresUnmappedMembers()
    {
        // Arrange
        FingerprintKey.UnmappedGetterReads = 0;
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<FingerprintInstance>()
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<FingerprintNode>()
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<FingerprintEdge>()
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            var key = GraphKey.Components(
                (FingerprintKey value) => new { value.Id },
                parts => new FingerprintKey { Id = parts.Id });

            model.HasGraph<FingerprintGraph>(graph =>
            {
                graph
                    .IsDirected()
                    .IsMultigraph();

                graph.Instances<FingerprintInstance>(instance => instance.HasGraphKey(key, row => new { row.Id }));
                graph.Nodes<FingerprintNode>(node => node
                    .HasGraphKey(key, row => new { Id = row.GraphId })
                    .HasNodeKey(key, row => new { row.Id }));

                graph.Edges<FingerprintEdge>(edge => edge
                    .HasGraphKey(key, row => new { Id = row.GraphId })
                    .HasEdgeKey(row => row.StorageId)
                    .HasSource(key, row => new { Id = row.FromId })
                    .HasTarget(key, row => new { Id = row.ToId }));
            });
        });

        var access = context.Graph<FingerprintGraph>();
        var graphArgument = new FingerprintKey(7, "graph-first");
        var anchorArgument = new FingerprintKey(3, "anchor-first");
        var first = access
            .InGraph(graphArgument)
            .Structural()
            .ReachableFrom(anchorArgument);

        var equivalent = access
            .InGraph(new FingerprintKey(7, "graph-unused-different"))
            .Structural()
            .ReachableFrom(new FingerprintKey(3, "anchor-unused-different"));

        var changedGraph = access
            .InGraph(new FingerprintKey(8, "graph-first"))
            .Structural()
            .ReachableFrom(new FingerprintKey(3, "anchor-first"));

        var changedAnchor = access
            .InGraph(new FingerprintKey(7, "graph-first"))
            .Structural()
            .ReachableFrom(new FingerprintKey(4, "anchor-first"));

        // Act
        var binding = Binding(first);
        var equalBinding = Binding(equivalent);
        var differentGraph = Binding(changedGraph);
        var differentAnchor = Binding(changedAnchor);
        graphArgument.MoveTo(8);
        var mutatedGraph = Binding(first);
        graphArgument.MoveTo(7);
        anchorArgument.MoveTo(4);
        var mutatedAnchor = Binding(first);

        // Assert
        Assert.Equal(binding, equalBinding);
        Assert.NotEqual(binding, differentGraph);
        Assert.NotEqual(binding, differentAnchor);
        Assert.NotEqual(binding, mutatedGraph);
        Assert.NotEqual(binding, mutatedAnchor);
        Assert.Equal(0, FingerprintKey.UnmappedGetterReads);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Binding_ReusedQueryBinding_ObservesChangedByteArrayAnchorValuesBetweenCalls()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<FingerprintInstance>()
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<BinaryFingerprintNode>()
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<BinaryFingerprintNode>()
                .Property(row => row.Key)
                .HasColumnType("varbinary(64)");

            model
                .Entity<BinaryFingerprintEdge>()
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<BinaryFingerprintEdge>()
                .Property(row => row.From)
                .HasColumnType("varbinary(64)");

            model
                .Entity<BinaryFingerprintEdge>()
                .Property(row => row.To)
                .HasColumnType("varbinary(64)");

            model.HasGraph<BinaryFingerprintGraph>(graph =>
            {
                graph
                    .IsDirected()
                    .IsMultigraph();

                graph.Instances<FingerprintInstance>(instance => instance.HasGraphKey(row => row.Id));
                graph.Nodes<BinaryFingerprintNode>(node => node
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Key));

                graph.Edges<BinaryFingerprintEdge>(edge => edge
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.StorageId)
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To));
            });
        });

        byte[] anchor = [1, 2];
        var query = context
            .Graph<BinaryFingerprintGraph>()
            .InGraph(7)
            .Structural()
            .ReachableFrom(anchor);

        // Act
        var original = Binding(query);
        anchor[1] = 3;
        var changed = Binding(query);

        // Assert
        Assert.NotEqual(original, changed);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
