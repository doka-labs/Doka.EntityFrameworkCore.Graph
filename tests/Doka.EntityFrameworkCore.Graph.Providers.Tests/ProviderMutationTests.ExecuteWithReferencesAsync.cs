namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderMutationTests
{
    /// <summary>
    /// Associates each generated reference with its actual input correlation instead of row ordering.
    /// </summary>
    [Theory]
    [MemberData(nameof(Sources))]
    public async Task ExecuteWithReferencesAsync_GeneratedBulk_RetainsExactCorrelationsAndCallbackLifetime(
        string target,
        int source
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = ProviderSeed.Writer(host);
        var query = host
            .Inputs
            .OrderByDescending(row => row.Id)
            .Select(row =>
                new CorrelatedEdgeInput<EdgeInput<long>, string>(
                    row.Correlation,
                    new EdgeInput<long>(
                        1L,
                        row.Id == 1
                            ? 2L
                            : 3L)));

        var rows = await query.ToListAsync(cancellationToken);
        var operation = source switch
        {
            0 => writer.CreateCorrelatedEdges(rows),
            1 => writer.CreateCorrelatedEdges(Stream(rows, cancellationToken)),
            _ => writer.CreateCorrelatedEdgesFrom(query),
        };

        GraphEffectSet<GraphCreatedEdge<long, long, long, string>>? borrowed = null;
        List<CreatedProjection> owned = [];

        // Act
        var receipt = await operation.ExecuteWithReferencesAsync(
            async (references, callbackCancellationToken) =>
            {
                borrowed = references;
                owned = await references
                    .Select(row => new CreatedProjection(row.Correlation, row.Edge.Key))
                    .ToListAsync(callbackCancellationToken);
            },
            cancellationToken);

        var expired = await Record.ExceptionAsync(() => borrowed!.LongCountAsync(cancellationToken));
        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphCreateBatchReceipt(2), receipt);
        Assert.Equal(2, owned.Count);
        Assert.Equal(
            2,
            owned
                .Select(row => row.Key)
                .Distinct()
                .Count());

        Assert.All(
            owned,
            row => Assert.Equal(
                row.Correlation == "first"
                    ? 2L
                    : 3L,
                stored.Single(edge => edge.Id == row.Key)
                    .Target));

        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(expired)
                .Code);

        Assert.Empty(host.ChangeTracker.Entries());
    }
}
