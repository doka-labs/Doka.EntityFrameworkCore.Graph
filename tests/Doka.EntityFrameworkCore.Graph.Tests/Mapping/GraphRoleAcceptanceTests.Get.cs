namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRoleAcceptanceTests
{
    [Fact]
    public void Get_CallerArrayMutationAfterModelCreation_CannotChangeTheCachedConstantSnapshot()
    {
        // Arrange
        byte[] callerValue = [1, 2, 3];
        byte[] expected = [1, 2, 3];
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model
                .Entity<BasicEdge>()
                .Property(row => row.BinaryPayload)
                .HasColumnType("varbinary(128)")
                .HasMaxLength(128);

            model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge
                .HasData(
                    new GraphData<byte[]?>("binary-constant"),
                    data => data
                        .SetConstant(row => row.BinaryPayload, callerValue))));
        });

        var descriptor = OfflineModelFixture.Descriptor<BasicGraph>(context);
        var initialManifest = context.Model.FindAnnotation("Doka:Graph:Manifest")!.Value;

        // Act
        callerValue[0] = 99;
        var cached = GraphModelMapping.Get(context.Model, typeof(BasicGraph));
        var constant = OfflineModelFixture
            .Source<BasicEdge>(cached)
            .Roles
            .Single(role =>
                role is { Kind: GraphRoleKind.DataAssignment, Name: "binary-constant" })
            .Constant!;

        // Assert
        Assert.Same(descriptor, cached);
        Assert.Equal(expected, Assert.IsType<byte[]>(constant.Value));
        Assert.Equal(initialManifest, context.Model.FindAnnotation("Doka:Graph:Manifest")!.Value);
        Assert.Contains(
            Convert.ToBase64String(expected),
            Assert.IsType<string>(initialManifest),
            StringComparison.Ordinal);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
