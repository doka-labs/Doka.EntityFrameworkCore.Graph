namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Preserves endpoint occurrences independently of physical address coalescing.</summary>
public sealed class GraphPrivateProofOriginTests
{
    /// <summary>Retains both declared FK meanings when one physical private coordinate is shared.</summary>
    [Fact]
    public void Bind_PhysicalShared_CoordinateRetainsBothCompletePrincipalCorrespondences()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, tagged: false));
        var descriptor = OfflineModelFixture.Descriptor<PlainGraph>(context);
        var source = descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);

        // Act
        var binding = GraphPrivateProofSchema.Bind(descriptor, source);
        var coordinate = Assert.Single(
            binding.Origins,
            candidate => candidate.Uses.Any(use =>
                use is GraphPrivateProofSchema.ForeignKeyOrigin));

        var uses = coordinate
            .Uses
            .OfType<GraphPrivateProofSchema.ForeignKeyOrigin>()
            .ToArray();

        // Assert
        Assert.Equal(2, binding.Address.Count);
        Assert.Equal(2, uses.Length);
        Assert.Same(source.SourceKey, uses[0].Key);
        Assert.Same(source.TargetKey, uses[1].Key);
        Assert.Same(uses[0].Dependent, uses[1].Dependent);
        Assert.NotSame(uses[0].Principal, uses[1].Principal);
        Assert.All(uses, use => Assert.Same(coordinate.Stored, use.Stored));
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Literal-driven Name layout preserves each principal row occurrence rather than a first alias.</summary>
    [Fact]
    public void Bind_NamedLiteral_CoordinatesKeepTheirActualSourceAndTargetOccurrences()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, tagged: true));
        var descriptor = OfflineModelFixture.Descriptor<TaggedGraph>(context);
        var source = descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);

        // Act
        var binding = GraphPrivateProofSchema.Bind(descriptor, source);
        var coordinates = binding
            .Origins
            .Select((coordinate, index) => (coordinate, index))
            .Where(item => item.coordinate.Uses.Any(use => use is GraphPrivateProofSchema.EndpointOrigin
            {
                Component.Property: not null,
            }))
            .ToArray();

        // Assert
        Assert.Equal(5, binding.Address.Count);
        Assert.Equal(2, coordinates.Length);
        Assert.NotSame(coordinates[0].coordinate.Stored, coordinates[1].coordinate.Stored);
        Assert.Equal(
            2,
            binding
                .Origins
                .SelectMany(coordinate => coordinate.Uses)
                .OfType<GraphPrivateProofSchema.EndpointOrigin>()
                .Count(origin => origin.Component.Literal is not null));

        for (var index = 0; index < coordinates.Length; index++)
        {
            var (coordinate, ordinal) = coordinates[index];
            var endpoint = Assert.IsType<GraphPrivateProofSchema.EndpointOrigin>(Assert.Single(coordinate.Uses));
            var expected = index == 0
                ? source.SourceKey!
                : source.TargetKey!;

            var opposite = index == 0
                ? source.TargetKey!
                : source.SourceKey!;

            var forward = GraphPrivateProofSchema.Project(binding, ordinal, 0, false);
            var reversed = GraphPrivateProofSchema.Project(binding, ordinal, 0, true);

            Assert.Same(expected, endpoint.Key);
            Assert.Same(expected, forward.Key);
            Assert.Same(opposite, reversed.Key);
            Assert.Equal(endpoint.Component.Path, reversed.Component!.Path);
            Assert.Same(endpoint.Component.Property!.Metadata, forward.CopiedProperty);
            Assert.Same(forward.CopiedProperty, reversed.CopiedProperty);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    private static void Configure(
        ModelBuilder model,
        bool tagged
    )
    {
        model
            .Entity<OriginNode>()
            .ToTable("OriginNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<OriginNode>()
            .HasAlternateKey(row => row.AltA);

        model
            .Entity<OriginNode>()
            .HasAlternateKey(row => row.AltB);

        model
            .Entity<OriginEdge>()
            .ToTable("OriginEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<OriginEdge>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.Endpoint)
            .HasPrincipalKey(row => row.AltA)
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<OriginEdge>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.Endpoint)
            .HasPrincipalKey(row => row.AltB)
            .OnDelete(DeleteBehavior.Restrict);

        if (tagged)
        {
            var key = GraphKey.Components(
                (TaggedKey value) => new
                {
                    value.Kind,
                    value.Id,
                },
                parts => new TaggedKey(parts.Kind, parts.Id));

            model.HasGraph<TaggedGraph>(graph =>
            {
                graph
                    .IsUndirected()
                    .FixedInstance(7L);

                graph.Nodes<OriginNode>(node => node.HasNodeKey(
                    key,
                    row => new
                    {
                        Kind = (byte)5,
                        row.Id,
                    }));

                graph.Edges<OriginEdge>(edge => edge
                    .HasSourceReference(row => row.From)
                    .HasTargetReference(row => row.To)
                    .PrivateProofs(proof => proof
                        .Version()
                        .ToTable("OriginProofs")));
            });
        }
        else
        {
            model.HasGraph<PlainGraph>(graph =>
            {
                graph
                    .IsUndirected()
                    .FixedInstance(7L);

                graph.Nodes<OriginNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<OriginEdge>(edge => edge
                    .HasSourceReference(row => row.From)
                    .HasTargetReference(row => row.To)
                    .PrivateProofs(proof => proof
                        .Version()
                        .ToTable("OriginProofs")));
            });
        }
    }

    /// <summary>Uses a plain canonical node family.</summary>
    public sealed class PlainGraph : GraphAccess<long, int> { }

    /// <summary>Uses a virtual literal before the canonical mapped identity.</summary>
    public sealed class TaggedGraph : GraphAccess<long, TaggedKey> { }

    /// <summary>Preserves the virtual family and mapped identity as separate coordinates.</summary>
    public sealed record TaggedKey(
        byte Kind,
        int Id
    );

    /// <summary>Declares distinct native alternate keys for the same canonical node family.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OriginNode
    {
        /// <summary>Gets or sets the canonical identity.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the source principal coordinate.</summary>
        public int AltA { get; set; }

        /// <summary>Gets or sets the target principal coordinate.</summary>
        public int AltB { get; set; }
    }

    /// <summary>Maps both endpoint references through the same physical dependent column.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OriginEdge
    {
        /// <summary>Gets or sets the physical edge locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the shared dependent coordinate.</summary>
        public int Endpoint { get; set; }

        /// <summary>Gets or sets the source occurrence.</summary>
        public OriginNode From { get; set; } = null!;

        /// <summary>Gets or sets the target occurrence.</summary>
        public OriginNode To { get; set; } = null!;
    }
}
