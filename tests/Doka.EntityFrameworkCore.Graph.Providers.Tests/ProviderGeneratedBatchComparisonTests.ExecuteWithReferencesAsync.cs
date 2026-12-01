namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderGeneratedBatchComparisonTests
{
    /// <summary>Preserves duplicate payloads/correlations and complete generated identities across batches.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(Cases))]
    public async Task ExecuteWithReferencesAsync_CompleteGeneratedIdentity_IsAttributedToItsActualInput(
        string target,
        bool bundled,
        bool typedData
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<BatchContext>(options => new BatchContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        host.Nodes.AddRange(new BatchNode { Id = 1 }, new BatchNode { Id = 2 }, new BatchNode { Id = 3 });
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var writer = host
            .Graph<BatchGraph>()
            .InGraph(1L)
            .WithQueryOptions(Options(bundled))
            .Mutations();

        GraphCreatedEdgesOperation<long, long, BatchKey, string> operation;

        if (typedData)
        {
            var rows = Enumerable
                .Range(0, 17)
                .Select(index =>
                    new CorrelatedEdgeInput<GraphDataInput<EdgeInput<long>, BatchData>, string>(
                        index == 16
                            ? "last"
                            : "same",
                        new GraphDataInput<EdgeInput<long>, BatchData>(
                            new EdgeInput<long>(
                                1,
                                index == 16
                                    ? 3
                                    : 2),
                            GraphValue.Specified(new BatchData("same", 17)))));

            operation = writer
                .WithData(BatchGraph.Data)
                .CreateCorrelatedEdges(rows);
        }
        else
        {
            var rows = Enumerable
                .Range(0, 17)
                .Select(index => new CorrelatedEdgeInput<EdgeInput<long>, string>(
                    index == 16
                        ? "last"
                        : "same",
                    new EdgeInput<long>(
                        1,
                        index == 16
                            ? 3
                            : 2)));

            operation = writer.CreateCorrelatedEdges(rows);
        }

        List<GraphCreatedEdge<long, long, BatchKey, string>> created = [];

        // Act
        var receipt = await operation.ExecuteWithReferencesAsync(
            async (references, callbackCancellationToken) =>
            {
                created = await references.ToListAsync(callbackCancellationToken);
            },
            cancellationToken);

        var stored = await host
            .Edges
            .AsNoTracking()
            .ToDictionaryAsync(row => row.Id, cancellationToken);

        // Assert
        Assert.Equal(new GraphCreateBatchReceipt(17), receipt);
        Assert.Equal(17, created.Count);
        Assert.Equal(
            17,
            created
                .Select(row => row.Edge.Key)
                .Distinct()
                .Count());

        Assert.Equal(16, created.Count(row => row.Correlation == "same"));
        Assert.All(
            created,
            row =>
            {
                var actual = stored[row.Edge.Key.Id];
                Assert.Equal(actual.Token, row.Edge.Key.Token);
                Assert.Equal("stored-token", row.Edge.Key.Token);
                Assert.Equal(
                    row.Correlation == "last"
                        ? 3L
                        : 2L,
                    actual.Target);

                Assert.Equal(
                    typedData
                        ? "same"
                        : "default",
                    actual.Payload);

                Assert.Equal(
                    typedData
                        ? 17L
                        : 0L,
                    actual.Amount);
            });

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        _output.WriteLine(
            "GENERATED_READBACK_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    comparison = "V13",
                    target,
                    bundled,
                    typedData,
                    rows = receipt.Created,
                    maximumBatch = 16,
                    nativeInsertTransport = "rowwise-actual-locator",
                }));
    }
}
