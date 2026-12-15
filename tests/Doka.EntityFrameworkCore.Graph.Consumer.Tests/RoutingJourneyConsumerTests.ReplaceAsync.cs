namespace Doka.Graph.Consumer.Tests;

public sealed partial class RoutingJourneyConsumerTests
{
    /// <summary>
    /// Rejects incomplete duration replacement atomically and preserves no-op versions and cancellation identity.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task ReplaceAsync_DurationCoverageFailureNoopAndCancellation_LeaveTheOwnerUsable(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var epoch = RoutingConsumerSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(host, cancellationToken, RoutingConsumerSeed.Link(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var edge = RoutingConsumerSeed
            .Writer(host)
            .Edge(11);

        var version = await edge.ReadVersionAsync(cancellationToken);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        // Act
        var noop = await edge
            .WithDurations(RoutingGraph.Fixed)
            .ReplaceAsync(TimeSpan.FromSeconds(1), cancellationToken);

        var same = await edge.ReadVersionAsync(cancellationToken);
        var failure = await Record.ExceptionAsync(() => edge
            .WithDurations(RoutingGraph.Profile)
            .ReplaceProfileAsync(
                GraphDurationProfile.Create(
                [
                    new GraphDurationSection.Constant(
                        new GraphTimeWindow(epoch, epoch.AddHours(1)),
                        TimeSpan.FromSeconds(2)),
                ]),
                cancellationToken));

        var cancellation =
            await Record.ExceptionAsync(() => edge.Availability.ReplaceAsync(GraphWindowSet.Empty, canceled.Token));

        var result = await RoutingConsumerSeed
            .Journey(host, durations: RoutingGraph.Profile)
            .DepartAt(epoch)
            .EarliestArrivalAsync(cancellationToken);

        var rows = await host
            .Sections
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        var resultJourney = Assert.IsType<GraphJourney<long, long, long>>(result.Journey);
        Assert.Equal(GraphChangeOutcome.Unchanged, noop.Outcome);
        Assert.Equal(version.Export(), same.Export());

        if (failure is not GraphMutationRejectedException)
        {
            Assert.Fail("Expected duration coverage rejection. Observed: " + failure);
        }

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(cancellation, exactMatch: false)
                .CancellationToken);

        Assert.Equal(epoch.AddSeconds(1), resultJourney.ArrivalUtc);
        Assert.Equal(
            TimeSpan.FromSeconds(1),
            Assert.Single(rows)
                .BaseDuration);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
