namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed class GraphVirtualEndpointIndexTests
{
    // WHY: These finite name/key inputs are only read or copied; reuse their arrays across cases.
    private static readonly string[] s_namesGraphIdLocalId = ["GraphId", "LocalId"];
    private static readonly string[] s_namesGraphIdToId = ["GraphId", "ToId"];
    private static readonly string[] s_namesGraphIdToKindToId = ["GraphId", "ToKind", "ToId"];

    [Theory]
    [InlineData("physical", 2, false)]
    [InlineData("mixed", 1, true)]
    [InlineData("equal-literals", 2, false)]
    [InlineData("different-literals", 1, true)]
    public void Descriptor_EndpointConstraints_PreserveAllCanonicalCoordinatesOrRequireRuntimeIntegrity(
        string shape,
        int expectedRelationships,
        bool runtimeIntegrity
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => Configure(model, shape));

        // Act
        var descriptor = OfflineModelFixture.Descriptor<EndpointGraph>(context);
        var node = context.Model.FindEntityType(typeof(Population))!;
        var edge = context.Model.FindEntityType(typeof(Relationship))!;
        var relationships = edge
            .GetForeignKeys()
            .Where(key => key.PrincipalEntityType == node)
            .ToArray();

        // Assert
        Assert.Equal(expectedRelationships, relationships.Length);
        Assert.Equal(
            runtimeIntegrity,
            descriptor.IntegrityObligations.Contains(GraphSchemaIntegrityObligation.ParticipationEndpointIntegrity));

        Assert.All(relationships, key => Assert.Equal(key.Properties.Count, key.PrincipalKey.Properties.Count));

        if (shape is "physical")
        {
            Assert.Contains(
                relationships,
                key => key
                    .Properties
                    .Select(property => property.Name)
                    .SequenceEqual(s_namesGraphIdToKindToId));
        }
        else if (shape is "equal-literals")
        {
            Assert.Contains(
                relationships,
                key => key
                    .Properties
                    .Select(property => property.Name)
                    .SequenceEqual(s_namesGraphIdToId));
        }
        else
        {
            Assert.DoesNotContain(relationships, key => key.Properties.Any(property => property.Name == "ToId"));
            Assert.Null(edge.FindProperty(nameof(Relationship.ToKind)));
        }

        if (shape is "mixed")
        {
            Assert.DoesNotContain(
                node.GetKeys(),
                key => key
                    .Properties
                    .Select(property => property.Name)
                    .SequenceEqual(s_namesGraphIdLocalId));
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void Descriptor_VirtualScope_CoordinateDoesNotCreateAPartialPrincipalAddress()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<Instance>()
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.Id);

            model
                .Entity<Population>()
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<Relationship>()
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<Relationship>()
                .Ignore(row => row.FromKind)
                .Ignore(row => row.ToKind);

            var scope = GraphKey.Components(
                (ResourceKey value) => new
                {
                    value.Kind,
                    value.LocalId,
                },
                parts => new ResourceKey(parts.Kind, parts.LocalId));

            model.HasGraph<ScopedEndpointGraph>(graph =>
            {
                graph
                    .IsDirected()
                    .IsMultigraph();

                graph.Instances<Instance>(instance => instance.HasGraphKey(
                    scope,
                    row => new
                    {
                        Kind = (byte)1,
                        LocalId = row.Id,
                    }));

                graph.Nodes<Population>(node => node
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            row.Kind,
                            LocalId = row.GraphId,
                        })
                    .HasNodeKey(row => row.LocalId));

                graph.Edges<Relationship>(edge => edge
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Kind = (byte)1,
                            LocalId = row.GraphId,
                        })
                    .HasEdgeKey(row => row.StorageId)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId));
            });
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<ScopedEndpointGraph>(context);
        var instance = context.Model.FindEntityType(typeof(Instance))!;
        var node = context.Model.FindEntityType(typeof(Population))!;
        var edge = context.Model.FindEntityType(typeof(Relationship))!;

        // Assert
        Assert.DoesNotContain(node.GetForeignKeys(), key => key.PrincipalEntityType == instance);
        Assert.Single(edge.GetForeignKeys(), key => key.PrincipalEntityType == instance);
        Assert.DoesNotContain(edge.GetForeignKeys(), key => key.PrincipalEntityType == node);
        Assert.DoesNotContain(
            node.GetKeys(),
            key => key
                .Properties
                .Select(property => property.Name)
                .SequenceEqual(s_namesGraphIdLocalId));

        Assert.Contains(GraphSchemaIntegrityObligation.ParticipationEndpointIntegrity, descriptor.IntegrityObligations);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    // WHY: Longer than the 100-line guide value. GraphKey.Components infers anonymous parts types that the HasGraph
    // projections must reproduce; no helper can name them, so the shapes and their graph stay in one method.
    private static void Configure(
        ModelBuilder model,
        string shape
    )
    {
        var literalNode = shape is "equal-literals" or "different-literals";

        ConfigureEndpointTables(model, shape, literalNode);

        var key = GraphKey.Components(
            (ResourceKey value) => new
            {
                value.Kind,
                value.LocalId,
            },
            parts => new ResourceKey(parts.Kind, parts.LocalId));

        model.HasGraph<EndpointGraph>(graph =>
        {
            graph
                .IsDirected()
                .IsMultigraph();

            graph.Instances<Instance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<Population>(node =>
            {
                node.HasGraphKey(row => row.GraphId);

                if (literalNode)
                {
                    node.HasNodeKey(
                        key,
                        row => new
                        {
                            Kind = (byte)1,
                            row.LocalId,
                        });
                }
                else
                {
                    node.HasNodeKey(
                        key,
                        row => new
                        {
                            row.Kind,
                            row.LocalId,
                        });
                }
            });

            graph.Edges<Relationship>(edge =>
            {
                edge
                    .HasGraphKey(row => row.GraphId)
                    .HasEdgeKey(row => row.StorageId);

                if (literalNode)
                {
                    edge.HasSource(
                        key,
                        row => new
                        {
                            Kind = (byte)1,
                            LocalId = row.FromId,
                        });
                }
                else
                {
                    edge.HasSource(
                        key,
                        row => new
                        {
                            Kind = row.FromKind,
                            LocalId = row.FromId,
                        });
                }

                if (shape is "physical")
                {
                    edge.HasTarget(
                        key,
                        row => new
                        {
                            Kind = row.ToKind,
                            LocalId = row.ToId,
                        });
                }
                else if (shape is "different-literals")
                {
                    edge.HasTarget(
                        key,
                        row => new
                        {
                            Kind = (byte)2,
                            LocalId = row.ToId,
                        });
                }
                else
                {
                    edge.HasTarget(
                        key,
                        row => new
                        {
                            Kind = (byte)1,
                            LocalId = row.ToId,
                        });
                }
            });
        });
    }

    private static void ConfigureEndpointTables(
        ModelBuilder model,
        string shape,
        bool literalNode
    )
    {
        model
            .Entity<Instance>()
            .ToTable("EndpointInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<Population>()
            .ToTable("EndpointPopulation")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<Relationship>()
            .ToTable("EndpointRelationships")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        if (literalNode)
        {
            model
                .Entity<Population>()
                .Ignore(row => row.Kind);

            model
                .Entity<Relationship>()
                .Ignore(row => row.FromKind);
        }

        if (shape is not "physical")
        {
            model
                .Entity<Relationship>()
                .Ignore(row => row.ToKind);
        }
    }

    public sealed class EndpointGraph : GraphAccess<long, ResourceKey, long>;

    public sealed class ScopedEndpointGraph : GraphAccess<ResourceKey, long, long>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Instance
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Population
    {
        public long StorageId { get; set; }
        public long GraphId { get; set; }
        public byte Kind { get; set; }
        public long LocalId { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Relationship
    {
        public long StorageId { get; set; }
        public long GraphId { get; set; }
        public byte FromKind { get; set; }
        public long FromId { get; set; }
        public byte ToKind { get; set; }
        public long ToId { get; set; }
    }
}
