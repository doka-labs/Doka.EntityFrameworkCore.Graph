namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationBindingTests
{
    [Fact]
    public void CreateAddRequest_DerivedAddressesAndDataClaims_DoNotMutateTheOriginalWriterOrEachOther()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(MutationForwardingFixture.ConfigureData);
        var writer = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations();

        var first = writer.Edge(1, 2);
        var second = writer.Edge(3, 4);
        var input = new EdgeInput<long>(1, 2);

        // Act
        var data = first
            .WithData(MutationForwardingFixture.Note)
            .CreateAddRequest(input, null);

        var plain = first.CreateAddRequest(input);
        var other = second.CreateRemoveRequest();

        // Assert
        Assert.Equal(new SimpleEdgeKey<long>(1, 2, EdgeKind.Directed), data.Operation.Key);
        Assert.Equal(data.Operation.Key, plain.Key);
        Assert.Equal(new SimpleEdgeKey<long>(3, 4, EdgeKind.Directed), other.Key);
        Assert.Same(input, plain.Structure);
        Assert.Same(input, data.Operation.Structure);
        Assert.Null(data.Values);
        Assert.False(plain.ReferenceOperand.IsSpecified);
        Assert.Same(plain.Binding, data.Operation.Binding);
        Assert.Same(plain.Binding, other.Binding);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
