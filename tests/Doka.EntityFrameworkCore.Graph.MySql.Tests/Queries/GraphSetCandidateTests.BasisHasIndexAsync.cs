namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSetCandidateTests
{
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task BasisHasIndexAsync_NullableRawNativeOrderIndex_PreservesReferencePagesAndBothSeekDirections(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var direct = Scope(host, false)
            .Nodes
            .OrderBy(node => node.Key == 2
                ? (long?)null
                : node.Key)
            .Select(node => node.Key);

        var indexed = host
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    Algorithms =
                        new GraphAlgorithmOptions { ResultBasisStrategy = GraphResultBasisStrategy.SharedIndexed },
                })
            .Nodes
            .OrderBy(node => node.Key == 2
                ? (long?)null
                : node.Key)
            .Select(node => node.Key);

        // Act
        var hasIndex = await BasisHasIndexAsync(indexed, cancellationToken);
        var expected = await direct.ToPageAsync(new GraphPageRequest.Offset(0, 2, true), cancellationToken);
        var first = await indexed.ToPageAsync(new GraphPageRequest.Offset(0, 2, true), cancellationToken);
        var next = await indexed.ToPageAsync(
            new GraphPageRequest.Seek(
                first.After,
                SeekDirection.Forward,
                2,
                true),
            cancellationToken);

        var previous = await indexed.ToPageAsync(
            new GraphPageRequest.Seek(
                next.Before,
                SeekDirection.Backward,
                2),
            cancellationToken);

        var directNext = await direct.ToPageAsync(
            new GraphPageRequest.Seek(
                first.After,
                SeekDirection.Forward,
                2,
                true),
            cancellationToken);

        // Assert
        Assert.True(hasIndex);
        Assert.Equal(new long[] { 2, 1 }, first.Items);
        Assert.Equal(expected.Items, first.Items);
        Assert.Equal(expected.After!.Export(), first.After!.Export());
        Assert.Equal(new long[] { 3, 4 }, next.Items);
        Assert.Equal(directNext.Items, next.Items);
        Assert.Equal(first.Items, previous.Items);
        Assert.Equal(6L, first.TotalCount);
        Assert.Equal(6L, next.TotalCount);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
