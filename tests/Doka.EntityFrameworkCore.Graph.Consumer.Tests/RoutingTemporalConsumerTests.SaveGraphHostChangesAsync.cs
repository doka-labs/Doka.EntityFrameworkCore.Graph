namespace Doka.Graph.Consumer.Tests;

public sealed partial class RoutingTemporalConsumerTests
{
    /// <summary>
    /// A controlled Host save publishes feature data through the retained graph boundary and rejects bad state.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task SaveGraphHostChangesAsync_ControlledHost_SaveValidatesFinalDurationAndPreservesFailedAtomicState(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(host, cancellationToken, RoutingConsumerSeed.Link(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var link = await host.Links.SingleAsync(cancellationToken);
        link.Duration = TimeSpan.FromSeconds(9);
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        var expected = RoutingConsumerSeed.Epoch.AddSeconds(9);
        var changed = await RoutingConsumerSeed
            .Journey(host)
            .DepartAt(RoutingConsumerSeed.Epoch)
            .EarliestArrivalAsync(cancellationToken);

        link.Duration = TimeSpan.FromTicks(-1);

        // Act
        var rejected =
            await Record.ExceptionAsync(() => host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken));

        host.ChangeTracker.Clear();
        var stored = await host
            .Links
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var recovered = await RoutingConsumerSeed
            .Journey(host)
            .DepartAt(RoutingConsumerSeed.Epoch)
            .EarliestArrivalAsync(cancellationToken);

        // Assert
        Assert.Equal(expected, changed.Journey!.ArrivalUtc);
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(rejected)
                .Reason);

        Assert.Equal(TimeSpan.FromSeconds(9), stored.Duration);
        Assert.Equal(expected, recovered.Journey!.ArrivalUtc);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
