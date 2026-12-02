namespace Doka.Graph.Consumer.Tests;

public sealed partial class RoutingTemporalConsumerTests
{
    /// <summary>
    /// Unions and splits canonical windows while an empty replacement retains Host owner and identity.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task ExtendAsync_Availability_UnionSplitEmptyAndNoopPreserveOwnerAndVersions(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var epoch = RoutingConsumerSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host = RoutingConsumerSeed.Context(database);
        await RoutingConsumerSeed.SeedAsync(host, cancellationToken, RoutingConsumerSeed.Link(11, 1, 4));
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var writer = RoutingConsumerSeed.Writer(host);
        var edge = writer.Edge(11);
        await edge.Availability.ReplaceAsync(RoutingConsumerSeed.Windows(epoch, epoch.AddHours(2)), cancellationToken);
        var before = await edge.ReadVersionAsync(cancellationToken);

        // Act
        var noop = await edge
            .IfVersion(before)
            .Availability
            .ExtendAsync(
                RoutingConsumerSeed.Windows(epoch.AddMinutes(10), epoch.AddMinutes(20)),
                cancellationToken);

        var same = await edge.ReadVersionAsync(cancellationToken);
        await edge.Availability.ExtendAsync(
            RoutingConsumerSeed.Windows(epoch.AddHours(2), epoch.AddHours(3)),
            cancellationToken);

        await new RoutingService(host).CloseAsync(
            11,
            RoutingConsumerSeed.Windows(epoch.AddHours(1), epoch.AddHours(2)),
            cancellationToken);

        var split = await host
            .LinkWindows
            .AsNoTracking()
            .OrderBy(row => row.StartUtc)
            .ToListAsync(cancellationToken);

        await edge.Availability.ReplaceAsync(GraphWindowSet.Empty, cancellationToken);
        var unavailable = await RoutingConsumerSeed
            .Scope(host)
            .AsOf(epoch)
            .Edges
            .LongCountAsync(cancellationToken);

        var retained = await host
            .Links
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var after = await edge.ReadVersionAsync(cancellationToken);
        var stale = await Record.ExceptionAsync(() => edge
            .IfVersion(before)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken));

        // Assert
        Assert.Equal(GraphChangeOutcome.Unchanged, noop.Outcome);
        Assert.Equal(before.Export(), same.Export());
        Assert.Equal(2, split.Count);
        Assert.Equal(epoch, split[0].StartUtc);
        Assert.Equal(epoch.AddHours(1), split[0].EndUtc);
        Assert.Equal(epoch.AddHours(2), split[1].StartUtc);
        Assert.Equal(epoch.AddHours(3), split[1].EndUtc);
        Assert.Equal(0L, unavailable);
        Assert.Equal(11L, retained.Id);
        Assert.Equal("link-11", retained.Label);
        Assert.NotEqual(before.Export(), after.Export());
        Assert.IsType<GraphMutationRejectedException>(stale);
        Assert.Equal(
            1L,
            await RoutingConsumerSeed
                .Scope(host)
                .Edges
                .LongCountAsync(cancellationToken));
    }
}
