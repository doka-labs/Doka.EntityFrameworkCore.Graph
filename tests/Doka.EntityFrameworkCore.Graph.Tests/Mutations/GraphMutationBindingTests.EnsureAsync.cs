namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationBindingTests
{
    [Fact]
    public async Task EnsureAsync_CompleteReferenceDescription_IsRetainedSeparatelyFromExplicitStructureClaim()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(MappingDefinitions.ConfigureScim);
        var scope = fixture
            .Context
            .Graph<ScimGraph>()
            .InGraph(new ScopeKey(Guid.Empty, Guid.Empty));

        var key = new MembershipId(Guid.NewGuid());
        var reference = new EdgeReference<ScopeKey, ResourceKey, MembershipId>(
            scope.Reference,
            key,
            new ResourceKey(0, 1),
            new ResourceKey(1, 2),
            EdgeKind.Directed);

        var input = new EdgeInput<ResourceKey>(new ResourceKey(0, 3), new ResourceKey(1, 4));

        // Act
        var receipt = await scope
            .Mutations()
            .Edge(reference)
            .EnsureAsync(input, TestContext.Current.CancellationToken);

        // Assert
        var request = Assert.IsType<GraphEdgeAddRequest<ScopeKey, ResourceKey, MembershipId>>(
            fixture.Executor.LastRequest);

        Assert.True(request.ReferenceOperand.IsSpecified);
        Assert.Equal(reference.Source, request.ReferenceOperand.Value.Source);
        Assert.Equal(reference.Target, request.ReferenceOperand.Value.Target);
        Assert.Same(input, request.Structure);
        Assert.Equal(key, receipt.Edge.Key);
        Assert.Equal(input.Source, receipt.Edge.Source);
        Assert.Equal(input.Target, receipt.Edge.Target);
        Assert.Equal(1, fixture.Executor.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task EnsureAsync_RequiredMissingOperands_PreserveTheActualCoreTypeCodeRoleAndObject(
        int role
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var expected = new GraphReferenceException((GraphReferenceRole)role, "Qualified missing operand.");
        fixture.Executor.Failure = expected;
        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(1, 2);

        // Act
        var error = await Record.ExceptionAsync(() => edge.EnsureAsync(
            new EdgeInput<long>(1, 2),
            TestContext.Current.CancellationToken));

        // Assert
        var actual = Assert.IsType<GraphReferenceException>(error);
        Assert.Same(expected, actual);
        Assert.Equal(GraphErrorCode.RequiredReferenceMissing, actual.Code);
        Assert.Equal((GraphReferenceRole)role, actual.Role);
        Assert.Null(GraphFailures.Inspect(actual));
        Assert.Equal(1, fixture.Executor.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task EnsureAsync_Qualified_ConflictsPreserveMutationCategoryReasonAndOriginalFailure(
        int reason
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var expected = new GraphMutationRejectedException((GraphMutationRejectionReason)reason, "Qualified conflict.");
        fixture.Executor.Failure = expected;
        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations()
            .Edge(1, 2);

        // Act
        var error = await Record.ExceptionAsync(() => edge.EnsureAsync(
            new EdgeInput<long>(1, 2),
            TestContext.Current.CancellationToken));

        // Assert
        var actual = Assert.IsType<GraphMutationRejectedException>(error);
        Assert.Same(expected, actual);
        Assert.Equal(GraphErrorCode.MutationRejected, actual.Code);
        Assert.Equal((GraphMutationRejectionReason)reason, actual.Reason);
        Assert.Null(GraphFailures.Inspect(actual));
    }
}
