namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Verifies the portable journal preference across compiled model reconstruction.</summary>
public sealed class GraphImageJournalManifestTests
{
    [Fact]
    public void Read_RequestedImageJournal_PreservesPreferenceWithoutIndexInventory()
    {
        // Arrange
        using var context = new JournalContext();

        // Act
        var restored = GraphCompiledModelBindings.Read(context.Model, typeof(Membership));

        // Assert
        Assert.True(restored.PreferImageJournal);
        Assert.Empty(restored.NodeIndexes);
    }

    [Fact]
    public void Read_UnknownImageJournalMarker_RejectsManifest()
    {
        // Arrange
        using var context = new JournalContext();
        var runtime = (RuntimeModel)context.Model;
        var manifest = JsonNode.Parse((string)runtime.FindAnnotation(GraphManifest.AnnotationName)!.Value!)!;
        manifest[1]![0]![19] = false;
        runtime.SetAnnotation(GraphManifest.AnnotationName, manifest.ToJsonString());

        // Act
        var failure = Record.Exception(() => GraphCompiledModelBindings.Read(runtime, typeof(Membership)));

        // Assert
        Assert.Equal(
            GraphMappingFailureReason.InvalidManifest,
            Assert.IsType<GraphMappingException>(failure)
                .Reason);
    }

    private sealed class Membership : GraphAccess<int, long>;

    private sealed class JournalContext : DbContext
    {
        protected override void OnConfiguring(
            DbContextOptionsBuilder optionsBuilder
        )
        {
            // WHY: The negative test corrupts its private model and must not affect later readers.
            optionsBuilder
                .EnableServiceProviderCaching(false)
                .UseSqlite("Data Source=:memory:", provider => provider.UseGraphs());
        }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<FixedNode>()
                .HasKey(node => node.Id);

            modelBuilder.HasGraph<Membership>(graph =>
            {
                graph
                    .IsDirected()
                    .FixedInstance(1)
                    .PreferChangeJournal();

                graph.Nodes<FixedNode>(node => node.HasNodeKey(row => row.Id));
            });
        }
    }
}
