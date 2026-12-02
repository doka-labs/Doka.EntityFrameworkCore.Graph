namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphIndexAcceptanceTests
{
    [Fact]
    public void Descriptor_QualifiedHostPaths_AreReusedWithDistinctForwardReverseAndUniqueOrderSuffixes()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasicHost(model);
            model
                .Entity<BasicEdge>()
                .HasIndex(
                    row => new
                    {
                        row.GraphId,
                        row.FromId,
                        row.ToId,
                        row.StorageId,
                    },
                    "HostForward")
                .HasDatabaseName("HostForward")
                .HasAnnotation("Host:Documentation", "Host access path");

            model
                .Entity<BasicEdge>()
                .HasIndex(
                    row => new
                    {
                        row.GraphId,
                        row.ToId,
                        row.FromId,
                        row.StorageId,
                    },
                    "HostReverse")
                .HasDatabaseName("HostReverse");

            model
                .Entity<BasicNode>()
                .HasIndex(
                    row => new
                    {
                        row.GraphId,
                        row.Rank,
                        row.Id,
                    },
                    "HostOrder")
                .HasDatabaseName("HostOrder");

            MappingDefinitions.DeclareBasic(model);
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var edge = context.Model.FindEntityType(typeof(BasicEdge))!;
        var node = context.Model.FindEntityType(typeof(BasicNode))!;

        // Assert
        Assert.Contains(
            descriptor.NativeFacts!.Indexes,
            index => index is { Name: "HostForward", SupportsLeftPrefix: true, HasUnsupportedOptions: false });

        Assert.Contains(edge.GetIndexes(), index => index.GetDatabaseName() == "HostForward");
        Assert.Contains(edge.GetIndexes(), index => index.GetDatabaseName() == "HostReverse");
        Assert.DoesNotContain(
            edge.GetIndexes(),
            index => !index.IsUnique
                && (Names(index.Properties)
                        .SequenceEqual(s_namesGraphIdFromIdToId)
                    || Names(index.Properties)
                        .SequenceEqual(s_namesGraphIdToIdFromId)));

        Assert.Single(
            node.GetIndexes(),
            index =>
                Names(index.Properties)
                    .SequenceEqual(s_namesGraphIdRankId));
    }

    [Theory]
    [InlineData("unknown-annotation")]
    [InlineData("filtered")]
    [InlineData("prefix")]
    [InlineData("unknown-engine")]
    public void Descriptor_UnqualifiedNativeFacets_DoNotProveAnOrderedLeftPrefix(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasicHost(model);
            var index = model
                .Entity<BasicEdge>()
                .HasIndex(
                    row =>
                        new
                        {
                            row.GraphId,
                            row.FromId,
                            row.ToId,
                            row.StorageId,
                        },
                    "UnqualifiedHostPath")
                .HasDatabaseName("UnqualifiedHostPath");

            switch (variant)
            {
                case "unknown-annotation":
                    index.HasAnnotation("Doka:MySql:FutureIndexMethod", "hash");
                    break;
                case "filtered":
                    index.HasFilter("FromId > 0");
                    break;
                case "prefix":
                    index.HasPrefixLength(4, 0, 0, 0);
                    break;
                case "unknown-engine":
                    model
                        .Entity<BasicEdge>()
                        .UseStorageEngine("UnqualifiedEngine");

                    break;
            }

            MappingDefinitions.DeclareBasic(model);
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var native = descriptor.NativeFacts!.Indexes.Single(index => index.Name == "UnqualifiedHostPath");
        var edge = context.Model.FindEntityType(typeof(BasicEdge))!;

        // Assert
        Assert.False(native.SupportsLeftPrefix);
        Assert.NotNull(native.Reason);
        var replacements = edge
            .GetIndexes()
            .Where(index =>
                Names(index.Properties)
                    .SequenceEqual(s_namesGraphIdFromIdToId))
            .ToArray();

        Assert.NotEmpty(replacements);
        if (variant == "unknown-engine")
        {
            Assert.Contains(
                GraphSchemaIntegrityObligation.NativeAccessPathQualification,
                descriptor.IntegrityObligations);
        }
        else
        {
            Assert.Contains(
                descriptor.NativeFacts.Indexes,
                index => replacements.Any(replacement =>
                        index.Name == replacement.Name || index.Name == replacement.GetDatabaseName())
                    && index is { SupportsLeftPrefix: true, HasPrefixLengths: false, HasUnsupportedOptions: false });
        }

        Assert.Contains(edge.GetIndexes(), index => index.GetDatabaseName() == "UnqualifiedHostPath");
    }

    [Fact]
    public void Descriptor_FilteredParticipation_DoesNotAddUnconditionalHostIdentityConstraints()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model.HasGraph<BasicGraph>(graph => graph.Nodes<BasicNode>(node => node.WhereSource(row => row.IsActive)));
        });

        // Act
        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var node = context.Model.FindEntityType(typeof(BasicNode))!;
        var edge = context.Model.FindEntityType(typeof(BasicEdge))!;

        // Assert
        Assert.DoesNotContain(
            node.GetKeys(),
            key =>
                Names(key.Properties)
                    .SequenceEqual(s_namesGraphIdId));

        Assert.DoesNotContain(
            node.GetIndexes(),
            index => index.IsUnique
                && Names(index.Properties)
                    .SequenceEqual(s_namesGraphIdId));

        Assert.DoesNotContain(edge.GetForeignKeys(), key => key.PrincipalEntityType == node);
        Assert.Contains(GraphSchemaIntegrityObligation.FilteredSourceIdentity, descriptor.IntegrityObligations);
        Assert.Contains(GraphSchemaIntegrityObligation.ParticipationEndpointIntegrity, descriptor.IntegrityObligations);
    }
}
