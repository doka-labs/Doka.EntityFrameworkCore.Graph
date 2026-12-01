namespace Doka.Graph.Tests;

/// <summary>Pins witness checks against valid data and isolated violations accepted by the result containers.</summary>
public sealed class GraphJourneyWitnessOracleSelfTests
{
    /// <summary>Verifies the checker consumes original facts rather than trusting consistent metadata.</summary>
    [Theory]
    [InlineData("none")]
    [InlineData("duration")]
    [InlineData("scope")]
    [InlineData("orientation")]
    [InlineData("forbidden-wait")]
    [InlineData("deadline")]
    public void AssertValid_Independently_DetectsIsolatedWitnessCorruption(
        string corruption
    )
    {
        // Arrange
        var domain = new JourneyOracleWindow(0, 4);
        var graph = new JourneyOracleGraph(
            [new JourneyOracleNode("S"), new JourneyOracleNode("B"), new JourneyOracleNode("T")],
            [
                new JourneyOracleEdge(11, "S", "B", [domain], [new JourneyOracleSection(domain, 1, 0, 1)]),
                new JourneyOracleEdge(12, "B", "T", [domain], [new JourneyOracleSection(domain, 1, 0, 1)]),
            ]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.EarliestArrival,
            latestArrival: corruption == "deadline"
                ? Utc(1)
                : null);

        var address = new GraphReference<string>("fixture");
        var firstAddress = corruption == "scope"
            ? new GraphReference<string>("other")
            : address;

        var secondDeparture = corruption == "forbidden-wait"
            ? 2
            : 1;

        var finalArrival = corruption == "duration"
            ? secondDeparture
            : secondDeparture + 1;

        var first = new GraphStep<string, string, int>(
            firstAddress,
            "S",
            "B",
            11,
            EdgeKind.Directed,
            corruption == "orientation");

        var second = new GraphStep<string, string, int>(address, "B", "T", 12, EdgeKind.Directed, false);
        var actual = new GraphJourney<string, string, int>(
            new NodeReference<string, string>(address, "S"),
            Utc(0),
            [
                new GraphJourneyStep<string, string, int>(first, Utc(0), Utc(0), Utc(1)),
                new GraphJourneyStep<string, string, int>(second, Utc(1), Utc(secondDeparture), Utc(finalArrival)),
            ]);

        // Act
        var error = Record.Exception(() => GraphJourneyWitnessOracle.AssertValid(graph, "S", "T", request, actual));

        // Assert
        Assert.Equal(corruption == "none", error is null);
    }

    /// <summary>Accepts a different optimal branch while rejecting a valid but slower journey.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AssertOptimal_FastestOptimality_DoesNotImposeAnAbsoluteArrivalOrCanonicalTie(
        bool optimal
    )
    {
        // Arrange
        var early = new JourneyOracleWindow(0, 1);
        var late = new JourneyOracleWindow(2, 3);
        var graph = new JourneyOracleGraph(
            [new JourneyOracleNode("S"), new JourneyOracleNode("T")],
            [
                new JourneyOracleEdge(11, "S", "T", [early], [new JourneyOracleSection(early, 1, 0, 1)]),
                new JourneyOracleEdge(12, "S", "T", [late], [new JourneyOracleSection(late, 1, 0, 1)]),
                new JourneyOracleEdge(13, "S", "T", [late], [new JourneyOracleSection(late, 2, 0, 1)]),
            ]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.Fastest);

        var expected = GraphJourneyOracle.Solve(graph, "S", "T", request)
            ?? throw new InvalidOperationException("The literal reference must have an optimum.");

        var address = new GraphReference<string>("fixture");
        var edge = new GraphStep<string, string, int>(
            address,
            "S",
            "T",
            optimal
                ? 12
                : 13,
            EdgeKind.Directed,
            false);

        var actual = new GraphJourney<string, string, int>(
            new NodeReference<string, string>(address, "S"),
            Utc(0),
            [
                new GraphJourneyStep<string, string, int>(
                    edge,
                    Utc(2),
                    Utc(2),
                    Utc(
                        optimal
                            ? 3
                            : 4)),
            ]);

        // Act
        var error = Record.Exception(() =>
            GraphJourneyWitnessOracle.AssertOptimal(graph, "S", "T", request, expected, actual));

        // Assert
        Assert.Equal(optimal, error is null);
    }

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);
}
