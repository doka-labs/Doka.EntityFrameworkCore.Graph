namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks physical aliases at the existing common-test friendship boundary without database IO.</summary>
public sealed class GraphRelationalPhysicalAliasTests
{
    /// <summary>The finite Host index admits a complete table-sharing writer but no unrelated Host entity.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Get_PhysicalClosure_CapturesOnlyModelSelectedSameTableAliases(
        bool selectedAlias
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(Configure);
        var definition = OfflineModelFixture.Descriptor<AliasGraph>(context);
        var writer = context.Model.FindEntityType(typeof(Writer))!;
        var outside = context.Model.FindEntityType(typeof(Outside))!;
        var selected = selectedAlias
            ? writer
            : outside;

        var index = GraphModelMapping.GetHostSaveIndex(context.Model);
        GraphSourceDescriptor? actual = null;

        // Act
        var failure = Record.Exception(() => actual = GraphRelationalMutationPhysicalSources.Get(
            definition,
            selected));

        // Assert
        Assert.Contains(
            index.Find(writer)!.AdjacencyBindings,
            binding => ReferenceEquals(binding.Definition, definition));

        if (selectedAlias)
        {
            Assert.Null(failure);
            Assert.Same(writer, actual!.Metadata);
        }
        else
        {
            Assert.Null(actual);
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);

            Assert.DoesNotContain(
                GraphRelationalMutationPhysicalSources.All(definition),
                source => ReferenceEquals(source.Metadata, outside));
        }
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        var nodes = model.Entity<Node>();
        nodes
            .ToTable("PhysicalAliasNodes")
            .HasKey(row => row.StorageId);

        nodes.UseStorageEngine("InnoDB");
        nodes
            .Property(row => row.StorageId)
            .HasColumnName("StorageId")
            .ValueGeneratedNever();

        nodes
            .Property(row => row.CanonicalId)
            .HasColumnName("CanonicalId")
            .ValueGeneratedNever();

        var writers = model.Entity<Writer>();
        writers
            .ToTable("PhysicalAliasNodes")
            .HasKey(row => row.StorageId);

        writers.UseStorageEngine("InnoDB");
        writers
            .Property(row => row.StorageId)
            .HasColumnName("StorageId")
            .ValueGeneratedNever();

        writers
            .Property(row => row.CanonicalId)
            .HasColumnName("CanonicalId")
            .ValueGeneratedNever();

        nodes
            .HasOne(row => row.Writer)
            .WithOne(row => row.Graph)
            .HasForeignKey<Node>(row => row.StorageId)
            .IsRequired();

        writers
            .Navigation(row => row.Graph)
            .IsRequired();

        model
            .Entity<Outside>()
            .ToTable("PhysicalAliasOutside")
            .HasKey(row => row.Id);

        model
            .Entity<Edge>()
            .ToTable("PhysicalAliasEdges")
            .HasKey(row => row.Id);

        model
            .Entity<Edge>()
            .UseStorageEngine("InnoDB");

        model
            .Entity<Edge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model.HasGraph<AliasGraph>(graph =>
        {
            graph
                .HasIdentity("tests.physical-alias")
                .FixedInstance(1L)
                .IsDirected()
                .IsMultigraph();

            graph.Nodes<Node>(node => node.HasNodeKey(row => row.CanonicalId));
            graph.Edges<Edge>(edge => edge
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target));

            graph.Adjacency(storage => storage.ToTables("PhysicalAliasAdjacency"));
        });
    }

    private sealed class AliasGraph : GraphAccess<long, long, long> { }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Node
    {
        public long StorageId { get; set; }
        public long CanonicalId { get; set; }
        public Writer Writer { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Writer
    {
        public long StorageId { get; set; }
        public long CanonicalId { get; set; }
        public Node Graph { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Edge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Outside
    {
        public long Id { get; set; }
    }
}
