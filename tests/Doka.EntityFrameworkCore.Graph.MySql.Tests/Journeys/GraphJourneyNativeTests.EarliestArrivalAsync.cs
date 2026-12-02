namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJourneyNativeTests
{
    /// <summary>Compares one actual earliest-arrival or negative proof with its independent temporal fixture.</summary>
    /// <param name="target">The actual server target.</param>
    /// <param name="scenario">The independently selected temporal fixture.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task EarliestArrivalAsync_PublicJourneys_PreserveExactTemporalSemantics(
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

        var query = CreateJourneyQuery(context, scenario);
        using var observation = database.Probe.Observe();
        var expectedFailure = scenario is "fifo-required"
            or "missing-available"
            or "negative-available"
            or "heterogeneous-applicable"
            or "conflict-available";

        var expectedAbsence = scenario is "missing-unavailable"
            or "negative-unavailable"
            or "maximum-stay"
            or "conflict-unavailable";

        Exception? failure = null;
        GraphJourneyResult<long, int, int>? result = null;
        var exists = true;

        // Act
        if (expectedFailure)
        {
            failure = await Record.ExceptionAsync(() => query.EarliestArrivalAsync(cancellationToken));
        }
        else if (expectedAbsence)
        {
            exists = await query.ExistsAsync(cancellationToken);
        }
        else
        {
            result = await query.EarliestArrivalAsync(cancellationToken);
        }

        // Assert
        if (expectedFailure)
        {
            var error = Assert.IsType<GraphDurationException>(failure);
            Assert.Equal(
                scenario switch
                {
                    "fifo-required" => GraphDurationFailureReason.NonFifo,
                    "negative-available" => GraphDurationFailureReason.NegativeDuration,
                    "conflict-available" => GraphDurationFailureReason.ConflictingSections,
                    _ => GraphDurationFailureReason.MissingDuration,
                },
                error.DurationReason);
        }
        else if (expectedAbsence)
        {
            Assert.False(exists);
        }
        else
        {
            var actual = Assert.IsType<GraphJourneyResult<long, int, int>>(result);
            var journey = Assert.IsType<GraphJourney<long, int, int>>(actual.Journey);
            var expected = ExpectedJourney(scenario);
            Assert.True(actual.IsOptimal);
            Assert.Equal(At(expected.Arrival), journey.ArrivalUtc);
            Assert.Equal(At(expected.Departure), journey.FirstDepartureUtc);
            Assert.Equal(expected.Edges, journey.Select(step => step.Edge.Key));
            Assert.Equal(
                scenario switch
                {
                    "waiting" => 20,
                    "transfer" => 10,
                    _ => 0,
                },
                journey.TotalWaiting.Ticks);
        }

        AssertJourneyReadReleased(database, context, transaction);
    }

    /// <summary>Cancels after a genuine profile reader opens and verifies native cleanup and host reuse.</summary>
    /// <param name="target">The actual native target.</param>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task EarliestArrivalAsync_NativeProfileCancellation_PreservesTokenAndReleasesTheReader(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "affine"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, "affine", cancellationToken);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var interceptor = new ProfileCancellation(operation);
        await using var context = database.CreateContext(interceptor: interceptor);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<JourneyGraph>()
            .InGraph(7)
            .JourneysBetween(1, 3, s_profile, GraphEdgeAvailabilityRule.AtDeparture, JourneyWaiting.Forbidden)
            .DepartNoEarlierThan(s_epoch)
            .ArrivalNoLaterThan(At(200));

        using var observation = database.Probe.Observe();

        // Act
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            query.EarliestArrivalAsync(operation.Token));

        var count = await context
            .Set<JourneyNode>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.NotNull(interceptor.Reader);
        Assert.True(interceptor.Reader.IsClosed);
        Assert.Equal(operation.Token, error.CancellationToken);
        Assert.Equal(4, count);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
