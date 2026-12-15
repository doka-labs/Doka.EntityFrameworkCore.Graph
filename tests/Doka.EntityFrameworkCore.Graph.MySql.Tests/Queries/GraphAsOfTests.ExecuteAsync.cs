namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAsOfTests
{
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ExecuteAsync_MutationDelta_CapturesBothRelationsAtTheInheritedTemporalInstant(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var view = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .AsOf(s_start);

        var writer = view.Mutations();
        var request = writer
            .ReachabilityDelta()
            .WithQueryOptions(new GraphQueryOptions());

        long added = -1;
        long removed = -1;
        List<long>? targets = null;

        // Act
        var receipt = await writer
            .WithReachabilityDelta(request)
            .ExecuteAsync(
                async (children, callbackCancellationToken) =>
                {
                    await children
                        .Node(2)
                        .Availability
                        .ReplaceAsync(GraphWindowSet.Empty, callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    added = await effects.Reachability!.Added.LongCountAsync(callbackCancellationToken);
                    removed = await effects.Reachability.Removed.LongCountAsync(callbackCancellationToken);
                    targets = await effects
                        .Reachability
                        .Removed
                        .Where(change => change.Source.Key == 1)
                        .Select(change => change.Target.Key)
                        .ToListAsync(callbackCancellationToken);
                },
                cancellationToken);

        var actual = await context
            .Set<Node>()
            .AsNoTracking()
            .SingleAsync(row => row.GraphId == 7 && row.Id == 2, cancellationToken);

        var asOfContainsRemovedNode = await view.ContainsNodeAsync(2, cancellationToken);
        var structuralContainsRemovedNode = await view
            .Structural()
            .ContainsNodeAsync(2, cancellationToken);

        // Assert
        Assert.Equal(s_start, request.AsOfUtc);
        Assert.Null(
            request.Structural()
                .AsOfUtc);

        Assert.Equal(1, receipt.CompletedOperationCount);
        Assert.Equal(0, added);
        Assert.Equal(1, removed);
        Assert.Equal(new long[] { 2 }, targets);
        Assert.False(actual.Present);
        Assert.False(asOfContainsRemovedNode);
        Assert.True(structuralContainsRemovedNode);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
