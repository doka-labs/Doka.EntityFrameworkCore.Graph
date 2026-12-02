namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphAdjacencyModelTests
{
    [Theory]
    [InlineData("missing")]
    [InlineData("conflict")]
    [InlineData("collision")]
    public void GraphAdjacencyModel_IncompleteOrForeignOwnedAdjacencyAddresses_RejectBeforePublication(
        string variant
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);

            if (variant == "collision")
            {
                model
                    .Entity<ForeignOwner>()
                    .ToTable("FirstScope")
                    .HasKey(row => row.Id);
            }

            model.HasGraph<BasicGraph>(graph =>
            {
                if (variant == "missing")
                {
                    graph.Adjacency(storage => storage.CompactNodeReferences());
                }
                else
                {
                    graph.Adjacency(storage => storage.ToTables("First"));

                    if (variant == "conflict")
                    {
                        graph.Adjacency(storage => storage.ToTables("Second"));
                    }
                }
            });
        });

        // Act
        // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => _ = context.Model);

        // Assert
        if (variant == "conflict")
        {
            Assert.IsType<InvalidOperationException>(error);
        }
        else
        {
            Assert.IsType<GraphMappingException>(error);
        }

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
