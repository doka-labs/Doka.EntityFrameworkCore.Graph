namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRoleAcceptanceTests
{
    [Theory]
    [InlineData(GraphKind.Directed)]
    [InlineData(GraphKind.Undirected)]
    [InlineData(GraphKind.Mixed)]
    public void Graph_SimpleOwnerComponents_KeepCanonicalPathsThroughReorderedAndRenamedParts(
        GraphKind kind
    )
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model => MappingDefinitions.ConfigureSimpleOwners(model, kind));
        var accessType = kind switch
        {
            GraphKind.Directed => typeof(OwnerDirectedGraph),
            GraphKind.Undirected => typeof(OwnerUndirectedGraph),
            _ => typeof(OwnerMixedGraph),
        };

        // Act
        _ = kind switch
        {
            GraphKind.Directed => (object)context.Graph<OwnerDirectedGraph>(),
            GraphKind.Undirected => context.Graph<OwnerUndirectedGraph>(),
            _ => context.Graph<OwnerMixedGraph>(),
        };

        var descriptor = GraphModelMapping.Get(context.Model, accessType);
        var window = OfflineModelFixture.Source<OwnerWindow>(descriptor);
        var binding = window.Roles.Single(role => role.Kind == GraphRoleKind.WindowEdgeOwner)
            .KeyBinding!;

        var read = (Func<OwnerWindow, SimpleEdgeKey<ResourceKey>>)binding.Read!.Compile();
        var direction = kind == GraphKind.Undirected
            ? EdgeKind.Undirected
            : EdgeKind.Directed;

        var key = read(
            new OwnerWindow
            {
                Kind = 7,
                FromLocalId = 11,
                TargetKind = 9,
                ToLocalId = 13,
                Direction = direction,
            });

        // Assert
        Assert.Equal(
            s_namesFirstKindSecondLocalIdKindFirstLocalIdSecondKind,
            binding.CanonicalPaths.Select(path => string.Join(".", path)));

        Assert.Equal(
            s_namesKindToLocalIdDirectionFromLocalIdTargetKind,
            binding.Properties.Select(property => property.Name));

        Assert.Equal(new ResourceKey(7, 11), key.First);
        Assert.Equal(new ResourceKey(9, 13), key.Second);
        Assert.Equal(direction, key.Kind);
        Assert.NotEqual((byte)direction, key.First.Kind);
        Assert.Equal(
            "Direction",
            binding.Properties.Single(property => property.Name == "Direction")
                .Name);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
