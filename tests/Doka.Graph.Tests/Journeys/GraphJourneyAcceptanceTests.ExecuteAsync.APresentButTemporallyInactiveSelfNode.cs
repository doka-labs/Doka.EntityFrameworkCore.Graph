namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyAcceptanceTests
{
    /// <summary>Checks GX-SELF-INACTIVE as a completed negative with an existing operand.</summary>
    [Fact]
    public async Task ExecuteAsync_APresentButTemporallyInactiveSelfNode_HasNoZeroEdgeJourney()
    {
        // Arrange
        var windows = new JourneyLiteralAvailability([new GraphJourneyTemporalRange(10, 20)]);
        var source = new GraphJourneyReadSourceFixture<string>([Node("A", windows)], []);
        var traversal = Engine(source);

        // Act
        var actual = await traversal.ExecuteAsync(
            "A",
            "A",
            CreateRequest(),
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphJourneyOutcome.NoRoute, actual.Outcome);
        Assert.Null(actual.Journey);
        Assert.True(windows.OpenCalls > 0);
        Assert.Equal(0, windows.LiveCursors);
        AssertReleased(source);
    }

    /// <summary>Distinguishes ordinary node exclusion from required population references.</summary>
    [Theory]
    [InlineData("excluded-source", false)]
    [InlineData("excluded-target", false)]
    [InlineData("missing-source", true)]
    [InlineData("missing-target", true)]
    public async Task ExecuteAsync_PopulationReferences_AreNotOrdinaryTraversalFilters(
        string variant,
        bool referenceError
    )
    {
        // Arrange
        GraphJourneyNodeFacts<string>[] nodes = variant switch
        {
            "missing-source" => [Node("B")],
            "missing-target" => [GraphJourneyReadSourceFixture<string>.Node("A", isAdmitted: false)],
            _ =>
            [
                GraphJourneyReadSourceFixture<string>.Node("A", isAdmitted: variant != "excluded-source"),
                GraphJourneyReadSourceFixture<string>.Node("B", isAdmitted: variant != "excluded-target"),
            ],
        };

        var source = new GraphJourneyReadSourceFixture<string>(nodes, []);
        var traversal = Engine(source);
        GraphJourneyResult<string, string, int>? result = null;

        // Act
        var error = await Record.ExceptionAsync(async () => result = await traversal.ExecuteAsync(
            "A",
            "B",
            CreateRequest(),
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        if (referenceError)
        {
            Assert.Equal(
                GraphReferenceRole.Node,
                Assert.IsType<GraphReferenceException>(error)
                    .Role);
        }
        else
        {
            Assert.Null(error);
            Assert.NotNull(result);
            Assert.Equal(GraphJourneyOutcome.NoRoute, result.Outcome);
        }

        Assert.Equal(0, source.JourneyOpenCalls);
        AssertReleased(source);
    }

    /// <summary>Preserves terminal semantics for directed, undirected, mixed and parallel originals.</summary>
    [Theory]
    [InlineData("directed", false, false)]
    [InlineData("directed", true, true)]
    [InlineData("undirected", false, true)]
    [InlineData("undirected", true, true)]
    [InlineData("mixed", false, true)]
    [InlineData("parallel", false, true)]
    public async Task ExecuteAsync_OriginalGraphKindDirectionAndIdentity_RemainVisibleInTimedWitnesses(
        string variant,
        bool reverse,
        bool exists
    )
    {
        // Arrange
        var directed = Edge(11, "A", "B", 2, end: 10);
        var undirected = Edge(12, "B", "A", 1, end: 10) with { Kind = EdgeKind.Undirected };
        var graph = variant switch
        {
            "undirected" => new JourneyOracleGraph(
                [new JourneyOracleNode("A"), new JourneyOracleNode("B")],
                [undirected with { Key = 11 }],
                GraphKind.Undirected),
            "mixed" => new JourneyOracleGraph(
                [new JourneyOracleNode("A"), new JourneyOracleNode("B")],
                [directed, undirected],
                GraphKind.Mixed),
            "parallel" => CreateGraph(["A", "B"], directed, Edge(12, "A", "B", 1, end: 10)),
            _ => CreateGraph(["A", "B"], directed),
        };

        var source = GraphJourneyOracle.CreateSource(graph);
        var start = variant == "directed"
            ? "B"
            : "A";

        var target = variant == "directed"
            ? "A"
            : "B";

        var direction = reverse
            ? GraphTraversalDirection.Reverse
            : GraphTraversalDirection.Forward;

        var request = CreateRequest(wait: GraphJourneyWaitMode.Forbidden);
        var expected = GraphJourneyOracle.Solve(graph, start, target, request, direction);
        var traversal = Engine(source);

        // Act
        var actual = await traversal.ExecuteAsync(
            start,
            target,
            request,
            direction,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(exists, actual.Exists);

        if (expected is not null)
        {
            var journey = Assert.IsType<GraphJourney<string, string, int>>(actual.Journey);
            GraphJourneyWitnessOracle.AssertOptimal(
                graph,
                start,
                target,
                request,
                expected,
                journey,
                direction);

            Assert.Equal(
                variant is "mixed" or "parallel"
                    ? 12
                    : 11,
                journey[0].Edge.Key);
        }
        else
        {
            Assert.Null(actual.Journey);
        }

        AssertReleased(source);
    }

    /// <summary>Rejects a recognized source edge kind that contradicts the bound graph definition.</summary>
    [Fact]
    public async Task ExecuteAsync_AnOriginalKind_CannotEscapeTheBoundDefinitionRules()
    {
        // Arrange
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("A"), Node("B")],
            [new JourneyTestEdge<string>(11, "A", "B", TimeSpan.FromTicks(1), Kind: EdgeKind.Undirected)],
            new GraphRules(GraphKind.Directed));

        var traversal = Engine(source);

        // Act
        var error = await Record.ExceptionAsync(async () => await traversal.ExecuteAsync(
            "A",
            "B",
            CreateRequest(),
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(
            GraphErrorCode.InvalidData,
            Assert.IsType<GraphException>(error)
                .Code);

        Assert.Equal(
            "The edge kind is not permitted by the graph definition.",
            Assert.IsType<GraphException>(error)
                .Message);

        Assert.Equal(1, source.LastExecution?.ExaminedTransitions);
        AssertReleased(source);
    }
}
