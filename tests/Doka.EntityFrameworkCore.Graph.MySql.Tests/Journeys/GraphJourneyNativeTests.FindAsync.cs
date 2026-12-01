namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJourneyNativeTests
{
    /// <summary>Executes one independently selected witness or fastest terminal.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="scenario">The independent temporal fixture.</param>
    /// <param name="objective">The independently selected public terminal objective.</param>
    [Theory]
    [MemberData(nameof(ResultTerminalCases))]
    public async Task FindAsync_PublicJourneyResultTerminals_PreserveTheirDeclaredObjective(
        string target,
        string scenario,
        GraphJourneyObjective objective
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

        var query = CreateJourneyQuery(context, scenario);
        using var observation = database.Probe.Observe();

        // Act
        var result = objective switch
        {
            GraphJourneyObjective.Any => await query.FindAsync(cancellationToken),
            GraphJourneyObjective.Fastest => await query.FastestAsync(cancellationToken),

            // WHY: This route-bearing contract excludes the existence and arrival-only terminal forms.
            GraphJourneyObjective.Existence or GraphJourneyObjective.EarliestArrival
                => throw new ArgumentOutOfRangeException(nameof(objective)),
            _ => throw new ArgumentOutOfRangeException(nameof(objective)),
        };

        // Assert
        Assert.True(result.Exists);

        if (objective is GraphJourneyObjective.Fastest)
        {
            var expected = ExpectedJourney(scenario);
            Assert.True(result.IsOptimal);
            var journey = Assert.IsType<GraphJourney<long, int, int>>(result.Journey);
            Assert.Equal(
                scenario is "nonfifo"
                    ? 0
                    : expected.Arrival - expected.Departure,
                journey.Duration.Ticks);
        }

        AssertJourneyReadReleased(database, context, transaction);
    }

    /// <summary>Returns the complete zero-edge witness independently of each fixture's edge rules.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="scenario">The independent temporal fixture.</param>
    [Theory]
    [MemberData(nameof(SuccessfulJourneyCases))]
    public async Task FindAsync_PublicJourneyAlreadyAtTarget_HasNoDepartureOrElapsedDuration(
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

        var query = context
            .Graph<JourneyGraph>()
            .InGraph(7)
            .JourneysBetween(
                1,
                1,
                JourneyDurations(scenario),
                GraphEdgeAvailabilityRule.Throughout,
                JourneyWaiting.Forbidden)
            .DepartAt(s_epoch)
            .FirstDepartureNoLaterThan(At(-10));

        using var observation = database.Probe.Observe();

        // Act
        var result = await query.FindAsync(cancellationToken);

        // Assert
        var journey = Assert.IsType<GraphJourney<long, int, int>>(result.Journey);
        Assert.Empty(journey);
        Assert.Null(journey.FirstDepartureUtc);
        Assert.Equal(s_epoch, journey.ArrivalUtc);
        Assert.Equal(TimeSpan.Zero, journey.Duration);
        AssertJourneyReadReleased(database, context, transaction);
    }
}
