namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderMutationComparisonTests
{
    /// <summary>Retains native comparison domains when generated outputs require correlation staging.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(Inputs))]
    public async Task ExecuteWithReferencesAsync_RequestedCorrelations_UseTheExactNativeInputDomain(
        string target,
        int source,
        bool databaseStaging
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

        var writer = ProviderSeed
            .Scope(host)
            .WithQueryOptions(Options(databaseStaging))
            .Mutations();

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

        var inputTables = -1L;
        List<GraphCreatedEdge<long, long, long, string>> created = [];

        // Act
        var receipt = await operation.ExecuteWithReferencesAsync(
            async (references, callbackCancellationToken) =>
            {
                created = await references.ToListAsync(callbackCancellationToken);
                inputTables = await InputTablesAsync(host, database.Target, callbackCancellationToken);
            },
            cancellationToken);

        var stored = await host
            .Edges
            .AsNoTracking()
            .ToDictionaryAsync(row => row.Id, cancellationToken);

        // Assert
        Assert.Equal(new GraphCreateBatchReceipt(2), receipt);
        Assert.Equal(2, created.Count);
        Assert.Equal(
            2,
            created
                .Select(row => row.Edge.Key)
                .Distinct()
                .Count());

        Assert.All(
            created,
            row => Assert.Equal(
                row.Correlation == "first"
                    ? 2L
                    : 3L,
                stored[row.Edge.Key].Target));

        Assert.True(inputTables > 0);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        _output.WriteLine(
            "MUTATION_INPUT_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    comparison = "V12-output-fallback",
                    target,
                    source,
                    databaseStaging,
                    rows = receipt.Created,
                    inputTables,
                    includesCatalogProbe = true,
                }));
    }
}
