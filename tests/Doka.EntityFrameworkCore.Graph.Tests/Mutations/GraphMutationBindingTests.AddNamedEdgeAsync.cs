namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationBindingTests
{
    [Fact]
    public async Task AddNamedEdgeAsync_NamedDataAddition_PreservesDefaultIndependentKeyAndExplicitNullableNull()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(MappingDefinitions.ConfigureScim);
        var scope = fixture
            .Context
            .Graph<ScimGraph>()
            .InGraph(new ScopeKey(Guid.Empty, Guid.Empty));

        var input = new EdgeInput<ResourceKey>(new ResourceKey(0, 11), new ResourceKey(1, 22));
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var receipt = await scope
            .Mutations()
            .WithData(ScimGraph.Note)
            .AddNamedEdgeAsync(default, input, null, cancellationToken);

        // Assert
        var request = Assert.IsType<GraphEdgeDataAddRequest<ScopeKey, ResourceKey, MembershipId, string?>>(
            fixture.Executor.LastRequest);

        Assert.Equal(default, request.Operation.Key);
        Assert.Same(input, request.Operation.Structure);
        Assert.Same(ScimGraph.Note, request.Mapping);
        Assert.Null(request.Values);
        Assert.False(request.Operation.ReferenceOperand.IsSpecified);
        Assert.Equal(default, receipt.Edge.Key);
        Assert.Equal(GraphAddOutcome.AlreadyPresent, receipt.Outcome);
        Assert.Equal(cancellationToken, fixture.Executor.LastToken);
        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public async Task AddNamedEdgeAsync_OptionalPayloadMembers_PreserveOmissionSeparatelyFromExplicitNull()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(MappingDefinitions.ConfigureScim);
        var writer = fixture
            .Context
            .Graph<ScimGraph>()
            .InGraph(new ScopeKey(Guid.Empty, Guid.Empty))
            .Mutations();

        var structure = new EdgeInput<ResourceKey>(new ResourceKey(0, 11), new ResourceKey(1, 22));
        var values = new OptionalRelationValues(GraphValue.Omitted<string>(), GraphValue.Specified<string?>(null));

        // Act
        var receipt = await writer
            .WithData(ScimGraph.OptionalRelations)
            .AddNamedEdgeAsync(default, structure, values, TestContext.Current.CancellationToken);

        // Assert
        var request =
            Assert.IsType<GraphEdgeDataAddRequest<ScopeKey, ResourceKey, MembershipId, OptionalRelationValues>>(
                fixture.Executor.LastRequest);

        Assert.Same(values, request.Values);
        Assert.False(request.Values.Origin.IsSpecified);
        Assert.True(request.Values.Note.IsSpecified);
        Assert.Null(request.Values.Note.Value);
        Assert.Equal(GraphAddOutcome.AlreadyPresent, receipt.Outcome);
        Assert.Equal(1, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
