namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphIndexAcceptanceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GraphIndexAcceptance_NativeCollation_IsCapturedAndIncompatibleEndpointEqualityIsRejected(
        bool incompatible
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            model
                .Entity<TextNode>()
                .ToTable("TextNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<TextEdge>()
                .ToTable("TextEdges")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<TextNode>()
                .Property(row => row.Id)
                .IsRequired()
                .HasMaxLength(64)
                .UseCollation("utf8mb4_unicode_ci");

            model
                .Entity<TextEdge>()
                .Property(row => row.FromId)
                .IsRequired()
                .HasMaxLength(64)
                .UseCollation(
                    incompatible
                        ? "utf8mb4_bin"
                        : "utf8mb4_unicode_ci");

            model
                .Entity<TextEdge>()
                .Property(row => row.ToId)
                .IsRequired()
                .HasMaxLength(64)
                .UseCollation("utf8mb4_unicode_ci");

            model.HasGraph<TextGraph>(graph =>
            {
                graph
                    .IsDirected()
                    .FixedInstance(Guid.Empty);

                graph.Nodes<TextNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<TextEdge>(edge => edge
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId));
            });
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(context.Graph<TextGraph>);

        // Assert
        if (incompatible)
        {
            Assert.Equal(
                GraphMappingFailureReason.NativeFacetUnsupported,
                Assert.IsType<GraphMappingException>(error)
                    .Reason);
        }
        else
        {
            Assert.Null(error);
            var descriptor = GraphModelMapping.Get(context.Model, typeof(TextGraph));
            Assert.Equal(
                "utf8mb4_unicode_ci",
                descriptor.NativeFacts!.Properties.Single(property =>
                        property.EntityName == typeof(TextNode).FullName && property.PropertyName == "Id")
                    .Collation);

            Assert.Equal(
                64,
                descriptor.NativeFacts.Properties.Single(property =>
                        property.EntityName == typeof(TextNode).FullName && property.PropertyName == "Id")
                    .MaxLength);
        }
    }
}
