namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks shared endpoint selection against mapped principal tuples without a connection.</summary>
public sealed class GraphFeatureTargetSelectionTests
{
    /// <summary>Directed reversal and opposite undirected endpoints retain their independent meanings.</summary>
    /// <param name="kind">The qualified structural edge kind.</param>
    /// <param name="reverse">Whether traversal uses the reverse direction.</param>
    /// <param name="currentIsSource">Whether the current node matches the source endpoint.</param>
    /// <param name="selectSource">Whether the expected next node is the source endpoint.</param>
    [Theory]
    [InlineData(EdgeKind.Directed, false, true, false)]
    [InlineData(EdgeKind.Directed, false, false, false)]
    [InlineData(EdgeKind.Directed, true, true, true)]
    [InlineData(EdgeKind.Directed, true, false, true)]
    [InlineData(EdgeKind.Undirected, false, true, false)]
    [InlineData(EdgeKind.Undirected, true, true, false)]
    [InlineData(EdgeKind.Undirected, false, false, true)]
    [InlineData(EdgeKind.Undirected, true, false, true)]
    public void Match_DirectedAndUndirectedEdges_SelectsExpectedEndpoint(
        EdgeKind kind,
        bool reverse,
        bool currentIsSource,
        bool selectSource
    )
    {
        // Arrange
        var direction = reverse
            ? GraphTraversalDirection.Reverse
            : GraphTraversalDirection.Forward;

        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(GraphObservedRelationLayoutTests.ConfigureLookup);
        var definition = OfflineModelFixture.Descriptor<GraphObservedRelationLayoutTests.LookupGraph>(context);
        var source = definition.Sources.Single(value => value.Kind is GraphSourceKind.Edge);
        var nodes = definition.Sources.Single(value => value.Kind is GraphSourceKind.HostNode);
        var (from, to, original) = Rows();

        // Act
        var predicate = Predicate(source, nodes, kind, direction, currentIsSource);
        var matchesFrom = predicate(original, from);
        var matchesTo = predicate(original, to);

        // Assert
        Assert.Equal(selectSource, matchesFrom);
        Assert.Equal(!selectSource, matchesTo);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>A matching key cannot make an endpoint belong to another configured principal population.</summary>
    [Fact]
    public void Match_PrincipalSourceMismatch_RejectsUnrelatedPopulation()
    {
        // Arrange
        using var fixture = new OfflineModelFixture();
        using var context = fixture.Create(GraphObservedRelationLayoutTests.ConfigureLookup);
        var definition = OfflineModelFixture.Descriptor<GraphObservedRelationLayoutTests.LookupGraph>(context);
        var source = definition.Sources.Single(value => value.Kind is GraphSourceKind.Edge);
        var nodes = definition.Sources.Single(value => value.Kind is GraphSourceKind.HostNode);
        var unrelated = UnrelatedPopulation(nodes);
        var (from, _, original) = Rows();

        // Act
        var predicate = Predicate(source, unrelated, EdgeKind.Directed, GraphTraversalDirection.Reverse, true);
        var result = predicate(original, from);

        // Assert
        Assert.Equal(nodes.Path, source.SourceKey!.PrincipalSourcePath);
        Assert.False(result);
        Assert.Equal(0, fixture.Guard.OpenAttempts);
    }

    /// <summary>Builds the shared selection over the real endpoint metadata and interprets its CLR fields.</summary>
    private static Func<GraphObservedRelationLayoutTests.LookupEdge, GraphObservedRelationLayoutTests.LookupNode, bool>
        Predicate(
            GraphSourceDescriptor source,
            GraphSourceDescriptor nodes,
            EdgeKind kind,
            GraphTraversalDirection direction,
            bool currentIsSource
        )
    {
        var edge = Expression.Parameter(source.Metadata.ClrType, "edge");
        var node = Expression.Parameter(nodes.Metadata.ClrType, "node");
        var orientation = GraphFeatureTargetSelection.Orientation(Expression.Constant(kind), direction);
        var selected = GraphFeatureTargetSelection.Match(
            source,
            nodes,
            edge,
            node,
            orientation,
            Expression.Constant(currentIsSource));

        return Expression
            .Lambda<Func<
                GraphObservedRelationLayoutTests.LookupEdge,
                GraphObservedRelationLayoutTests.LookupNode,
                bool>>(
                new ClrProperties().Visit(selected)!,
                edge,
                node)
            .Compile(preferInterpretation: true);
    }

    /// <summary>Reuses the exact physical node mapping while selecting a different logical population.</summary>
    private static GraphSourceDescriptor UnrelatedPopulation(
        GraphSourceDescriptor nodes
    ) => new(
        nodes.Path + ":other",
        nodes.Metadata,
        nodes.Kind,
        nodes.GraphOwned,
        nodes.OwnerPath,
        nodes.GraphKey,
        nodes.Key,
        nodes.SourceKey,
        nodes.TargetKey,
        nodes.EdgeKind,
        nodes.Order,
        nodes.Roles,
        nodes.PrivateProofs,
        nodes.CreationProperties);

    /// <summary>Creates distinct canonical and alternate endpoint tuples for one isolated test case.</summary>
    private static (
        GraphObservedRelationLayoutTests.LookupNode From,
        GraphObservedRelationLayoutTests.LookupNode To,
        GraphObservedRelationLayoutTests.LookupEdge Edge) Rows()
    {
        var from = new GraphObservedRelationLayoutTests.LookupNode
        {
            Id = new Guid("10000000-0000-0000-0000-000000000001"),
            AltA = "from",
            AltB = 1,
        };

        var to = new GraphObservedRelationLayoutTests.LookupNode
        {
            Id = new Guid("20000000-0000-0000-0000-000000000002"),
            AltA = "to",
            AltB = 2,
        };

        var original = new GraphObservedRelationLayoutTests.LookupEdge
        {
            FromA = from.AltA,
            FromB = from.AltB,
            ToId = to.Id,
        };

        return (from, to, original);
    }

    /// <summary>Interprets CLR fields and literal markers; native comparison stays in provider tests.</summary>
    private sealed class ClrProperties : ExpressionVisitor
    {
        protected override Expression VisitMethodCall(
            MethodCallExpression node
        )
        {
            if (node.Method.DeclaringType == typeof(EF)
                && node.Method.Name == nameof(EF.Parameter))
            {
                return Visit(node.Arguments[0]);
            }

            if (node.Method.DeclaringType == typeof(EF)
                && node.Method.Name == nameof(EF.Property))
            {
                return Expression.Property(
                    Visit(node.Arguments[0]),
                    (string)((ConstantExpression)node.Arguments[1]).Value!);
            }

            return base.VisitMethodCall(node);
        }
    }
}
