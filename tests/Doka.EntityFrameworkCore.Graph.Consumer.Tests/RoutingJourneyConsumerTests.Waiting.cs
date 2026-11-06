namespace Doka.Graph.Consumer.Tests;

public sealed partial class RoutingJourneyConsumerTests
{
    /// <summary>Gets native servers with and without an optional arrival deadline.</summary>
    public static TheoryData<string, bool> UnrestrictedWaitingCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            foreach (var target in MariaDbTarget.Selected())
            {
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Profile-backed minute journeys close with unlimited waiting and no execution limits.</summary>
    [Theory]
    [MemberData(nameof(UnrestrictedWaitingCases))]
    public async Task MinuteProfilesPreserveUnrestrictedWaitingWithoutExecutionLimits(
        string target,
        bool deadline
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        var ready = RoutingConsumerSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, token, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(
            host,
            token,
            RoutingConsumerSeed.Link(11, 1, 2, seconds: 120),
            RoutingConsumerSeed.Link(12, 2, 4, seconds: 120),
            RoutingConsumerSeed.Link(13, 1, 4, seconds: 600));

        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);

        // Act
        var result = await new RoutingService(host).EarliestAsync(
            1,
            4,
            ready,
            null,
            deadline
                ? ready.AddHours(1)
                : null,
            null,
            null,
            token);

        // Assert
        var journey = Assert.IsType<GraphJourney<long, long, long>>(result.Journey);
        Assert.True(result.IsOptimal);
        Assert.Equal(ready.AddMinutes(4), journey.ArrivalUtc);
        Assert.Equal(ready, journey.FirstDepartureUtc);
        Assert.Equal(TimeSpan.Zero, journey.TotalWaiting);
        Assert.Equal(2, journey.Count);
        Assert.Equal(11, journey[0].Edge.Key);
        Assert.Equal(12, journey[1].Edge.Key);
    }
}
