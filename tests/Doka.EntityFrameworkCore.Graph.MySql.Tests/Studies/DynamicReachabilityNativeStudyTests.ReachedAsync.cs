namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class DynamicReachabilityNativeStudyTests
{
    /// <summary>Uses native fallback for composed, filtered and paged consumers.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Study")]
    [MemberData(nameof(Cases))]
    public async Task ReachedAsync_NativeCompositionFallback_PreservesFiltersPagesCountsAndBothDirections(
        string target,
        int strategy
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeStudyModel.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var study = new NativeDynamicReachabilityStudy(context, (StudyReachabilityStrategy)strategy);
        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7L)
            .Structural();

        var forward = scope
            .ReachableFrom(1)
            .IncludingAnchor()
            .Select(node => node.Key)
            .OrderBy(key => key);

        var reverse = scope
            .ReachableTo(4)
            .IncludingAnchor()
            .Select(node => node.Key)
            .OrderBy(key => key);

        var composed = scope
            .Nodes
            .WhereExists(scope.ReachableFrom(1), (node, reached) => node.Key == reached.Key)
            .Where(node => node.Key >= 3)
            .Select(node => node.Key)
            .OrderBy(key => key);

        // Act
        var candidateForward = await study.ReachedAsync(1, false, cancellationToken);
        var candidateReverse = await study.ReachedAsync(4, true, cancellationToken);
        var fallbackForward = await forward.ToListAsync(cancellationToken);
        var fallbackReverse = await reverse.ToListAsync(cancellationToken);
        var page = await composed.ToPageAsync(new GraphPageRequest.Offset(1, 2, true), cancellationToken);
        var empty = await composed.ToPageAsync(new GraphPageRequest.Offset(100, 2, true), cancellationToken);
        var count = await composed.LongCountAsync(cancellationToken);
        var restricted = await scope
            .WhereTraversalNodes(node => node.Key != 3)
            .ReachableFrom(1)
            .Select(node => node.Key)
            .OrderBy(key => key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(candidateForward, fallbackForward);
        Assert.Equal(candidateReverse, fallbackReverse);
        Assert.Equal(new long[] { 4, 5 }, page.Items);
        Assert.Equal(3L, page.TotalCount);
        Assert.Equal(3L, count);
        Assert.Empty(empty.Items);
        Assert.Equal(3L, empty.TotalCount);
        Assert.Equal(new long[] { 2, 4 }, restricted);
        Assert.Contains(5L, candidateForward);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
