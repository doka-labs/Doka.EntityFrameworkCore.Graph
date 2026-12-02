namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphMutationQualificationTests
{
    [Fact]
    public void InspectSupport_UnknownReferenceAlias_SupportIsReportedWithoutAffectingPlainLocalKeyInquiry()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(model =>
            GraphReferenceBindingTests.ConfigureText(model, false));

        var source = fixture
            .Context
            .Graph<GraphReferenceBindingTests.TextReferenceGraph>()
            .InGraph("alpha");

        var consumer = fixture
            .Context
            .Graph<GraphReferenceBindingTests.TextReferenceGraph>()
            .InGraph("ALPHA");

        var key = new SimpleEdgeKey<long>(1, 2, EdgeKind.Directed);
        var reference = new EdgeReference<string, long, SimpleEdgeKey<long>>(
            source.Reference,
            key,
            1,
            2,
            EdgeKind.Directed);

        var writer = consumer.Mutations();

        // Act
        var addressed = writer
            .Edge(reference)
            .InspectSupport(GraphEdgeMutationOperation.Remove);

        var plain = writer
            .Edge(key)
            .InspectSupport(GraphEdgeMutationOperation.Remove);

        // Assert
        Assert.Equal(GraphSupportStatus.Undetermined, addressed.Status);
        Assert.Contains(addressed.Requirements, requirement => requirement.Code == "GraphInstanceComparisonRequired");
        Assert.Equal(GraphSupportStatus.Supported, plain.Status);
        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void InspectSupport_MissingExecutorInspection_ReportsARequirementWithoutClaimingAProductiveRoute()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(registerExecutor: false);
        var writer = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations();

        // Act
        var support = writer.InspectSupport(GraphMutationOperation.EnsureEdge);

        // Assert
        Assert.Equal(GraphSupportStatus.Unsupported, support.Status);
        Assert.Equal(
            "MutationExecutorRequired",
            Assert.Single(support.Requirements)
                .Code);

        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void InspectSupport_CommonAndNativeRequirements_AreCombinedWithoutLosingEitherDimension()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        fixture.Executor.Support = new GraphSupport(
            GraphSupportStatus.Conditional,
            [new GraphSupportRequirement("NativeHostTransactionRequired")]);

        var edge = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .WhereTraversalNodes(node => node.Key != 5)
            .Mutations()
            .Edge(1, 2);

        // Act
        var support = edge.InspectSupport(GraphEdgeMutationOperation.Remove);

        // Assert
        Assert.Equal(GraphSupportStatus.Unsupported, support.Status);
        Assert.Equal(
            s_namesUnrestrictedMutationScopeRequiredNativeHostTransactionRequired,
            support.Requirements.Select(requirement => requirement.Code));

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void InspectSupport_ExplicitStructuralView_SatisfiesOnlyTheCommonTemporalViewRequirement()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(MappingDefinitions.ConfigureRoutes);
        var writer = fixture
            .Context
            .Graph<RouteGraph>()
            .InGraph(Guid.Empty)
            .Structural()
            .Mutations();

        // Act
        var support = writer.InspectSupport(GraphMutationOperation.EnsureEdge);

        // Assert
        Assert.Equal(GraphSupportStatus.Supported, support.Status);
        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Fact]
    public void InspectSupport_CommonPresenceQualification_DoesNotDemandHypotheticalInsertOnlyValues()
    {
        // Arrange
        using var fixture = new MutationForwardingFixture(model =>
        {
            MappingDefinitions.ConfigureBasic(model);
            model
                .Entity<BasicEdge>()
                .Property<string>("RequiredCreationValue")
                .IsRequired();
        });

        var writer = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations();

        // Act
        var support = writer.InspectSupport(GraphMutationOperation.EnsureEdge);

        // Assert
        Assert.Equal(GraphSupportStatus.Supported, support.Status);
        Assert.Empty(support.Requirements);
        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InspectSupport_UnknownPublic_SupportOperationsAreArgumentErrorsWithoutANativeCall(
        bool addressed
    )
    {
        // Arrange
        using var fixture = new MutationForwardingFixture();
        var writer = fixture
            .Context
            .Graph<BasicGraph>()
            .InGraph(Guid.Empty)
            .Mutations();

        // Act
        var error = Record.Exception(() => addressed
            ? writer
                .Edge(1, 2)
                .InspectSupport((GraphEdgeMutationOperation)99)
            : writer.InspectSupport((GraphMutationOperation)99));

        // Assert
        Assert.Equal(
            "operation",
            Assert.IsType<ArgumentOutOfRangeException>(error)
                .ParamName);

        Assert.Equal(0, fixture.Executor.Calls);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }
}
