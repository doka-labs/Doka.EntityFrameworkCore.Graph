namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationComparisonTests
{
    /// <summary>Checks plain/typed generated readback with nonconsecutive native input ordinals.</summary>
    [Theory]
    [MemberData(nameof(Inputs))]
    public async Task MeasureAsync_BundledGeneratedReadback_PreservesCompoundIdentityAndRealOrdinalGaps(
        string target,
        bool bundled,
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
        await host.Database.ExecuteSqlRawAsync(
            """SET SESSION auto_increment_increment = 3; SET SESSION auto_increment_offset = 2""",
            cancellationToken);

        var options = new GraphQueryOptions
        {
            Algorithms = new GraphAlgorithmOptions
            {
                MutationComparison = new GraphMutationComparisonOptions
                {
                    InputCapture = GraphInputCaptureStrategy.DatabaseStaging,
                    GeneratedCapture = bundled
                        ? GraphGeneratedCaptureStrategy.BundledReadback
                        : GraphGeneratedCaptureStrategy.Rowwise,
                },
            },
        };

        var writer = host
            .Graph<CompoundComparisonGraph>()
            .InGraph(7L)
            .WithQueryOptions(options)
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
                .WithData(CompoundComparisonGraph.Data)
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
        using var observation = database.Probe.Observe();
        List<NativeOperationMeasurement> measurements = [];

        // Act
        var receipt = await NativeOperationComparison.MeasureAsync(
            "generated-readback",
            host,
            database,
            measurements,
            operationCancellationToken => operation.ExecuteWithReferencesAsync(
                async (references, callbackCancellationToken) =>
                {
                    created = await references.ToListAsync(callbackCancellationToken);
                },
                operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var commands = database.Probe.Commands;
        var stored = await host
            .Set<ComparisonEdge>()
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

        Assert.All(created, row => Assert.Equal(2L, row.Edge.Key.Id % 3));
        Assert.Equal(
            bundled,
            commands.Any(command => command.Sql.Contains(
                "doka-graph-generated-batch",
                StringComparison.Ordinal)));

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
                    increment = 3,
                    offset = 2,
                    operation = measurements[0],
                }));
    }

    /// <summary>Preserves the native correlation domain when generated output requires an input table.</summary>
    [Theory]
    [MemberData(nameof(Inputs))]
    public async Task MeasureAsync_RequestedCorrelations_UseTheExactNativeInputDomain(
        string target,
        bool databaseStaging,
        bool asynchronous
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
        var options = new GraphQueryOptions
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

        var writer = host
            .Graph<ComparisonGraph>()
            .InGraph(7L)
            .WithQueryOptions(options)
            .Mutations();

        var rows = new[]
        {
            new CorrelatedEdgeInput<EdgeInput<long>, string>("second", new EdgeInput<long>(1, 3)),
            new CorrelatedEdgeInput<EdgeInput<long>, string>("first", new EdgeInput<long>(1, 2)),
        };

        var operation = asynchronous
            ? writer.CreateCorrelatedEdges(Stream(rows, operationCancellationToken: cancellationToken))
            : writer.CreateCorrelatedEdges(rows);

        List<GraphCreatedEdge<long, long, long, string>> created = [];
        using var observation = database.Probe.Observe();
        List<NativeOperationMeasurement> measurements = [];

        // Act
        var receipt = await NativeOperationComparison.MeasureAsync(
            "input-capture-and-create",
            host,
            database,
            measurements,
            operationCancellationToken => operation.ExecuteWithReferencesAsync(
                async (references, callbackCancellationToken) =>
                {
                    created = await references.ToListAsync(callbackCancellationToken);
                },
                operationCancellationToken),
            operationCancellationToken: cancellationToken);

        var commands = database.Probe.Commands;
        var stored = await host
            .Set<ComparisonEdge>()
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

        Assert.Contains(
            commands,
            command => command.Sql.Contains(
                    "CREATE TEMPORARY TABLE",
                    StringComparison.OrdinalIgnoreCase)
                && command.Sql.Contains("bulk", StringComparison.Ordinal));

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        _output.WriteLine(
            "MUTATION_INPUT_COMPARISON "
            + JsonSerializer.Serialize(
                new
                {
                    comparison = "V12-output-fallback",
                    target,
                    databaseStaging,
                    asynchronous,
                    rows = receipt.Created,
                    operation = measurements[0],
                }));
    }
}
