namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJourneyNativeTests
{
    /// <summary>Checks the independently selected shared-duration or constrained-first-departure result.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="scenario">The independent temporal fixture.</param>
    /// <param name="expectedArrival">The literal expected arrival offset in ticks.</param>
    [Theory]
    [MemberData(nameof(JourneyResultBoundaryCases))]
    public async Task EarliestArrivalAsync_PublicJourneyResultBoundaries_KeepTheirExactArrival(
        string target,
        string scenario,
        long expectedArrival
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, scenario),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, scenario, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = scenario is "ties"
            ? context
                .Graph<JourneyGraph>()
                .InGraph(7)
                .JourneysBetween(
                    1,
                    3,
                    new GraphDurations("shared"),
                    GraphEdgeAvailabilityRule.AtDeparture,
                    JourneyWaiting.Forbidden)
                .DepartAt(s_epoch)
            : CreateJourneyQuery(context, scenario)
                .FirstDepartureNoLaterThan(s_epoch);

        using var observation = database.Probe.Observe();

        // Act
        var result = await query.EarliestArrivalAsync(cancellationToken);

        // Assert
        var journey = Assert.IsType<GraphJourney<long, int, int>>(result.Journey);
        Assert.Equal(At(expectedArrival), journey.ArrivalUtc);

        if (scenario is "ties")
        {
            Assert.Single(journey);
        }

        AssertJourneyReadReleased(database, context, transaction);
    }

    /// <summary>Later terminal calls cannot invalidate the first owned witness of a reused description.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="scenario">The positive native fixture reused across terminal shapes.</param>
    [Theory]
    [MemberData(nameof(SuccessfulJourneyCases))]
    public async Task EarliestArrivalAsync_ReusedJourneyDescription_PreservesItsAlreadyOwnedWitness(
        string target,
        string scenario
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, scenario),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, scenario, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<JourneyGraph>()
            .InGraph(7);

        var query = CreateJourneyQuery(scope, scenario);
        var zeroQuery = scope
            .JourneysBetween(
                1,
                1,
                JourneyDurations(scenario),
                GraphEdgeAvailabilityRule.Throughout,
                JourneyWaiting.Forbidden)
            .DepartAt(s_epoch)
            .FirstDepartureNoLaterThan(At(-10));

        var expected = ExpectedJourney(scenario);
        using var observation = database.Probe.Observe();

        // Act
        // WHY: Sequential terminal calls are the subject here: they must not invalidate the first owned result.
        var first = await query.EarliestArrivalAsync(cancellationToken);
        var exists = await query.ExistsAsync(cancellationToken);
        var found = await query.FindAsync(cancellationToken);
        var fastest = await query.FastestAsync(cancellationToken);
        var exploredExists = await query.ExploreExistsAsync(cancellationToken);
        var exploredFind = await query.ExploreFindAsync(cancellationToken);
        var exploredEarliest = await query.ExploreEarliestArrivalAsync(cancellationToken);
        var exploredFastest = await query.ExploreFastestAsync(cancellationToken);
        var zero = await zeroQuery.FindAsync(cancellationToken);

        // Assert
        var zeroJourney = Assert.IsType<GraphJourney<long, int, int>>(zero.Journey);
        Assert.Empty(zeroJourney);
        Assert.Null(zeroJourney.FirstDepartureUtc);
        Assert.Equal(s_epoch, zeroJourney.ArrivalUtc);
        Assert.Equal(TimeSpan.Zero, zeroJourney.Duration);

        var journey = Assert.IsType<GraphJourney<long, int, int>>(first.Journey);
        Assert.True(first.IsOptimal);
        Assert.Equal(At(expected.Arrival), journey.ArrivalUtc);
        Assert.Equal(At(expected.Departure), journey.FirstDepartureUtc);
        Assert.Equal(expected.Edges, journey.Select(step => step.Edge.Key));
        Assert.True(exists);
        Assert.True(found.Exists);
        Assert.True(fastest.IsOptimal);
        Assert.Equal(
            scenario is "nonfifo"
                ? 0
                : expected.Arrival - expected.Departure,
            Assert.IsType<GraphJourney<long, int, int>>(fastest.Journey)
                .Duration.Ticks);

        Assert.True(exploredExists.IsComplete);
        Assert.True(exploredFind.IsComplete);
        Assert.True(exploredEarliest.IsComplete);
        Assert.True(exploredFastest.IsComplete);
        AssertJourneyReadReleased(database, context, transaction);
    }
}
