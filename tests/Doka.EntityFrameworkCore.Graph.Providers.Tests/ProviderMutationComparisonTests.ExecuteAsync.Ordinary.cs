namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderMutationComparisonTests
{
    /// <summary>Consumes the real small-input direct path without requesting native correlation output.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(OrdinaryInputs))]
    public async Task ExecuteAsync_Ordinary_ExecuteUsesDirectCaptureOnlyForSmallFiniteSources(
        string target,
        int source,
        bool databaseStaging,
        bool typedData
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

        GraphBulkMutation<GraphCreateBatchReceipt> operation;

        if (typedData)
        {
            var query = host
                .Inputs
                .OrderBy(row => row.Id)
                .Select(row =>
                    new GraphDataInput<EdgeInput<long>, ProviderEdgeData>(
                        new EdgeInput<long>(row.Source, row.Target),
                        GraphValue.Specified(new ProviderEdgeData(row.Correlation))));

            var rows = await query.ToListAsync(cancellationToken);
            var dataWriter = writer.WithData(ProviderGraph.EdgeData);
            operation = source switch
            {
                0 => dataWriter.CreateEdges(rows),
                1 => dataWriter.CreateEdges(Stream(rows, cancellationToken)),
                _ => dataWriter.CreateEdgesFrom(query),
            };
        }
        else
        {
            var query = host
                .Inputs
                .OrderBy(row => row.Id)
                .Select(row => new EdgeInput<long>(row.Source, row.Target));

            var rows = await query.ToListAsync(cancellationToken);
            operation = source switch
            {
                0 => writer.CreateEdges(rows),
                1 => writer.CreateEdges(Stream(rows, cancellationToken)),
                _ => writer.CreateEdgesFrom(query),
            };
        }

        GraphCreateBatchReceipt? receipt = null;
        var inputTables = -1L;

        // Act
        await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, callbackCancellationToken) =>
                {
                    receipt = await operation.ExecuteAsync(callbackCancellationToken);
                },
                async (_, callbackCancellationToken) =>
                {
                    inputTables = await InputTablesAsync(host, database.Target, callbackCancellationToken);
                },
                cancellationToken);

        var stored = await host
            .Edges
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphCreateBatchReceipt(2), receipt);
        Assert.Equal(2, stored.Count);
        Assert.All(stored, row => Assert.Equal(6L, row.Target));
        Assert.Equal(
            typedData
                ? s_expectedProviderMutationComparison1
                : s_expectedProviderMutationComparison2,
            stored
                .Select(row => row.Label)
                .Order());

        Assert.Equal(databaseStaging || source == 2, inputTables > 0);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        _output.WriteLine(
            "MUTATION_INPUT_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    comparison = "V12",
                    target,
                    source,
                    databaseStaging,
                    typedData,
                    rows = receipt!.Created,
                    inputTables,
                    includesCatalogProbeAndOuterDirectGroup = true,
                }));
    }

    /// <summary>Never writes a complete prefix when the finite source fails at its final disposal.</summary>
    [Theory]
    [MemberData(nameof(Strategies))]
    public async Task ExecuteAsync_SourceDisposalFailure_PrecedesEveryAuthoritativeEffect(
        string target,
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

        var expected = new InvalidOperationException("The finite source failed while releasing its final owner.");
        var source = new FailingDisposalSource(expected);
        var operation = ProviderSeed
            .Scope(host)
            .WithQueryOptions(Options(databaseStaging))
            .Mutations()
            .CreateEdges(source);

        // Act
        var failure = await Record.ExceptionAsync(() => operation.ExecuteAsync(cancellationToken));
        var stored = await host
            .Edges
            .AsNoTracking()
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        Assert.Equal(0, stored);
        Assert.Equal(1, source.Disposals);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Preserves the actual beginning through alternative paths, parallel originals and detachment.</summary>
    [Theory(Explicit = true)]
    [Trait("Lane", "Comparison")]
    [MemberData(nameof(Strategies))]
    public async Task ExecuteAsync_ReconstructedOldFacts_PreserveFilteredGroupNetDeltas(
        string target,
        bool reconstruct
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(
            host,
            cancellationToken,
            ProviderSeed.Edge(11, 1, 2),
            ProviderSeed.Edge(12, 2, 4),
            ProviderSeed.Edge(13, 1, 3),
            ProviderSeed.Edge(14, 3, 4),
            ProviderSeed.Edge(15, 4, 1),
            ProviderSeed.Edge(16, 1, 2));

        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var options = new GraphQueryOptions
        {
            Algorithms = new GraphAlgorithmOptions
            {
                MutationComparison = new GraphMutationComparisonOptions
                {
                    DeltaCapture = reconstruct
                        ? GraphDeltaCaptureStrategy.ReconstructOldView
                        : GraphDeltaCaptureStrategy.InitialPairs,
                },
            },
        };

        var writer = ProviderSeed
            .Scope(host)
            .WithQueryOptions(options)
            .Mutations();

        var selected = writer
            .ReachabilityDelta()
            .Targets(node => node.Key != 1L);

        List<long> added = [];
        List<long> removed = [];

        // Act
        await writer
            .WithReachabilityDelta(selected)
            .ExecuteAsync(
                async (group, callbackCancellationToken) =>
                {
                    await group
                        .Edge(12L)
                        .RemoveAsync(callbackCancellationToken);

                    await group.AddNamedEdgeAsync(17L, new EdgeInput<long>(2, 5), callbackCancellationToken);
                    await group
                        .Node(3L)
                        .DetachAsync(callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    added = await effects.Reachability!
                        .Added
                        .Where(pair => pair.Source.Key == 1L)
                        .Select(pair => pair.Target.Key)
                        .ToListAsync(callbackCancellationToken);

                    removed = await effects
                        .Reachability
                        .Removed
                        .Where(pair => pair.Source.Key == 1L)
                        .Select(pair => pair.Target.Key)
                        .ToListAsync(callbackCancellationToken);
                },
                cancellationToken);

        var reached = await ProviderSeed
            .Scope(host)
            .ReachableFrom(1L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 5 }, added.Order());
        Assert.Equal(new long[] { 3, 4 }, removed.Order());
        Assert.Equal(new long[] { 2, 5 }, reached.Order());
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        _output.WriteLine(
            "MUTATION_DELTA_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    comparison = "V14",
                    target,
                    reconstruct,
                    initialNodes = 6,
                    initialOriginals = 6,
                    initialNonselfPairs = 12,
                    outputOrigin = 1,
                    added = added.Count,
                    removed = removed.Count,
                }));
    }

    /// <summary>Excludes reflexive pairs after an actual origin is removed in either delta representation.</summary>
    [Theory]
    [MemberData(nameof(Strategies))]
    public async Task ExecuteAsync_RemovingAnOrigin_DoesNotReportImplicitSelfPairs(
        string target,
        bool reconstruct
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 2));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var options = new GraphQueryOptions
        {
            Algorithms = new GraphAlgorithmOptions
            {
                MutationComparison = new GraphMutationComparisonOptions
                {
                    DeltaCapture = reconstruct
                        ? GraphDeltaCaptureStrategy.ReconstructOldView
                        : GraphDeltaCaptureStrategy.InitialPairs,
                },
            },
        };

        var writer = ProviderSeed
            .Scope(host)
            .WithQueryOptions(options)
            .Mutations();

        List<GraphReachabilityChange<long, long>> removed = [];

        // Act
        await writer
            .WithReachabilityDelta(writer.ReachabilityDelta())
            .ExecuteAsync(
                async (group, callbackCancellationToken) =>
                {
                    await group
                        .Node(1L)
                        .DetachAsync(callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    removed = await effects.Reachability!.Removed.ToListAsync(callbackCancellationToken);
                },
                cancellationToken);

        // Assert
        var lost = Assert.Single(removed);
        Assert.Equal(1L, lost.Source.Key);
        Assert.Equal(2L, lost.Target.Key);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
