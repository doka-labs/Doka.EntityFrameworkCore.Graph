namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class DynamicReachabilityNativeStudyTests
{
    /// <summary>Checks exact group net deltas against study sets before and after the atomic operation.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task ExecuteAsync_AtomicGroupDelta_MatchesInitialAndFinalStudyRelations(
        string target,
        int strategy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(context, cancellationToken);
        await GraphLocalEdgeMutationTests.SeedOriginalAsync(context, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var study = new NativeDynamicReachabilityStudy(context, (StudyReachabilityStrategy)strategy);
        var writer = context
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        var before = await PairsAsync(study, cancellationToken);
        List<(long Source, long Target)>? added = null;
        long removed = -1;

        // Act
        await writer
            .WithReachabilityDelta(
                writer
                    .ReachabilityDelta()
                    .Structural())
            .ExecuteAsync(
                async (children, callbackCancellationToken) =>
                {
                    await children
                        .Edge(1L, 2L)
                        .RemoveAsync(callbackCancellationToken);

                    await children.AddEdgeAsync(1L, 2L, callbackCancellationToken);
                    await children.AddEdgeAsync(2L, 3L, callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    var changes = await effects.Reachability!.Added.ToListAsync(callbackCancellationToken);
                    added = changes
                        .Select(change => (change.Source.Key, change.Target.Key))
                        .Order()

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToList();

                    removed = await effects.Reachability.Removed.LongCountAsync(callbackCancellationToken);
                },
                cancellationToken);

        var after = await PairsAsync(study, cancellationToken);

        // Assert
        Assert.NotNull(added);
        Assert.Equal(
            after
                .Except(before)
                .Order(),
            added);

        Assert.Equal(
            before
                .Except(after)
                .LongCount(),
            removed);

        Assert.Equal(new[] { (1L, 3L), (2L, 3L) }, added);
    }
}
