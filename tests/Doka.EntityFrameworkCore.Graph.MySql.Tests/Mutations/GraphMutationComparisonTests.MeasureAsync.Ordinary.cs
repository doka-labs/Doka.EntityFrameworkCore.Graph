namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationComparisonTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Measures the real direct input candidate separately from requested-correlation fallback.</summary>
    [Theory]
    [MemberData(nameof(OrdinaryInputs))]
    public async Task MeasureAsync_Ordinary_ExecuteUsesDirectCaptureOnlyForSmallFiniteSources(
        string target,
        int source,
        bool databaseStaging,
        bool typedData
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

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var options = InputCaptureOptions(databaseStaging);
        var writer = host
            .Graph<CompoundComparisonGraph>()
            .InGraph(7L)
            .WithQueryOptions(options)
            .Mutations();

        var nodes = host
            .Set<NativeNode>()
            .Where(row => row.GraphId == 7L && row.Id != 1L)
            .OrderBy(row => row.Id);

        GraphBulkMutation<GraphCreateBatchReceipt> operation;

        if (typedData)
        {
            // WHY: Keep projected typed data row-dependent. EF rejects an already folded
            // GraphValue constant in client projection before the bulk route can be exercised.
            var query = nodes.Select(row => new GraphDataInput<EdgeInput<long>, BatchData>(
                new EdgeInput<long>(1L, row.Id),
                GraphValue.Specified(new BatchData("typed", row.Id + 15L))));

            var rows = await query.ToListAsync(cancellationToken);
            var dataWriter = writer.WithData(CompoundComparisonGraph.Data);
            operation = source switch
            {
                0 => dataWriter.CreateEdges(rows),
                1 => dataWriter.CreateEdges(Stream(rows, operationCancellationToken: cancellationToken)),
                _ => dataWriter.CreateEdgesFrom(query),
            };
        }
        else
        {
            var query = nodes.Select(row => new EdgeInput<long>(1L, row.Id));
            var rows = await query.ToListAsync(cancellationToken);
            operation = source switch
            {
                0 => writer.CreateEdges(rows),
                1 => writer.CreateEdges(Stream(rows, operationCancellationToken: cancellationToken)),
                _ => writer.CreateEdgesFrom(query),
            };
        }

        GraphCreateBatchReceipt? receipt = null;
        using var observation = database.Probe.Observe();
        List<NativeOperationMeasurement> measurements = [];

        // Act
        await NativeOperationComparison.MeasureAsync(
            "ordinary-input-capture-and-create",
            host,
            database,
            measurements,
            operationCancellationToken => writer
                .WithDirectChanges()
                .ExecuteAsync(
                    async (_, callbackCancellationToken) =>
                    {
                        receipt = await operation.ExecuteAsync(callbackCancellationToken);
                    },
                    (_, _) => Task.CompletedTask,
                    operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var commands = database.Probe.Commands;
        var stored = await host
            .Set<ComparisonEdge>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new GraphCreateBatchReceipt(2), receipt);
        Assert.Equal(
            new long[] { 2, 3 },
            stored
                .Select(row => row.Target)
                .Order());

        Assert.All(
            stored,
            row =>
            {
                Assert.Equal(
                    typedData
                        ? "typed"
                        : "default",
                    row.Payload);

                Assert.Equal(
                    typedData
                        ? row.Target + 15L
                        : 0L,
                    row.Amount);
            });

        Assert.Equal(
            databaseStaging || source == 2,
            commands.Any(command => command.Sql.Contains("CREATE TEMPORARY TABLE", StringComparison.OrdinalIgnoreCase)
                && command.Sql.Contains("bulk", StringComparison.Ordinal)));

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
                    includesOuterDirectGroup = true,
                    operation = measurements[0],
                }));
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Retains the actual pre-group paths when callbacks remove old nodes and change alternatives.</summary>
    [Theory]
    [MemberData(nameof(DeltaCases))]
    public async Task MeasureAsync_OldNativeFacts_ReconstructExactSelectedNetDelta(
        string target,
        bool reconstruct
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

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeNodes` (`GraphId`,`Id`,`TenantId`,`Enabled`) VALUES (7,4,0,1),(7,5,0,1);
            INSERT INTO `BulkComparisonEdges` (`Id`,`GraphId`,`Source`,`Target`)
            VALUES (11,7,1,2),(12,7,2,4),(13,7,1,3),(14,7,3,4),(15,7,4,1),(16,7,1,2)
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var options = DeltaCaptureOptions(reconstruct);
        var graph = host
            .Graph<ComparisonGraph>()
            .InGraph(7L)
            .WithQueryOptions(options);

        var writer = graph.Mutations();
        var selected = writer
            .ReachabilityDelta()
            .Targets(node => node.Key != 1L);

        List<long> added = [];
        List<long> removed = [];
        using var observation = database.Probe.Observe();
        List<NativeOperationMeasurement> measurements = [];

        // Act
        await NativeOperationComparison.MeasureAsync(
            "group-and-net-delta",
            host,
            database,
            measurements,
            operationCancellationToken => writer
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
                    operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var commands = database.Probe.Commands;
        var reached = await graph
            .ReachableFrom(1L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(new long[] { 5 }, added.Order());
        Assert.Equal(new long[] { 3, 4 }, removed.Order());
        Assert.Equal(new long[] { 2, 5 }, reached.Order());
        Assert.Equal(
            reconstruct,
            commands.Any(command => command.Sql.Contains("doka-graph-old-view", StringComparison.Ordinal)));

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
                    initialNodes = 5,
                    initialOriginals = 6,
                    initialNonselfPairs = 12,
                    outputOrigin = 1,
                    added = added.Count,
                    removed = removed.Count,
                    operation = measurements[0],
                }));
    }

    private static GraphQueryOptions InputCaptureOptions(
        bool databaseStaging
    ) => new()
    {
        Algorithms = new GraphAlgorithmOptions
        {
            MutationComparison = new GraphMutationComparisonOptions
            {
                InputCapture = databaseStaging
                    ? GraphInputCaptureStrategy.DatabaseStaging
                    : GraphInputCaptureStrategy.AdaptiveDirect,
            },
        },
    };

    private static GraphQueryOptions DeltaCaptureOptions(
        bool reconstruct
    ) => new()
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
}
