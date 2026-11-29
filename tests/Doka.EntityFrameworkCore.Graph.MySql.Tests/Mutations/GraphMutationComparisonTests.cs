namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks productive direct/staged bulk input and old-view reconstruction on joint native targets.</summary>
public sealed class GraphMutationComparisonTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphMutationComparisonTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Gets both immutable input strategies and ordinary versus asynchronous finite sources.</summary>
    public static TheoryData<string, bool, bool> Inputs
    {
        get
        {
            var data = new TheoryData<string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, false, false);
                data.Add(target.Alias, false, true);
                data.Add(target.Alias, true, false);
                data.Add(target.Alias, true, true);
            }

            return data;
        }
    }

    /// <summary>Gets every finite input form with plain or explicitly mapped data.</summary>
    public static TheoryData<string, int, bool, bool> OrdinaryInputs
    {
        get
        {
            var data = new TheoryData<string, int, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                for (var source = 0; source < 3; source++)
                {
                    data.Add(target.Alias, source, false, false);
                    data.Add(target.Alias, source, false, true);
                    data.Add(target.Alias, source, true, false);
                    data.Add(target.Alias, source, true, true);
                }
            }

            return data;
        }
    }

    /// <summary>Gets native targets and both complete beginning-view representations.</summary>
    public static TheoryData<string, bool> DeltaCases
    {
        get
        {
            var data = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, false);
                data.Add(target.Alias, true);
            }

            return data;
        }
    }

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
        var measurements = new List<NativeOperationMeasurement>();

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
        var measurements = new List<NativeOperationMeasurement>();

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
        var measurements = new List<NativeOperationMeasurement>();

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
            commands.Any(command =>
                command.Sql.Contains("CREATE TEMPORARY TABLE", StringComparison.OrdinalIgnoreCase)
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
        var measurements = new List<NativeOperationMeasurement>();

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
            commands.Any(command => command.Sql.Contains(
                "doka-graph-old-view",
                StringComparison.Ordinal)));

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

    private static async IAsyncEnumerable<T> Stream<T>(
        IReadOnlyList<T> rows,
        [EnumeratorCancellation] CancellationToken operationCancellationToken
    )
    {
        // WHY: Check cancellation before yielding each row from the supplied read-only list.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < rows.Count; index++)
        {
            operationCancellationToken.ThrowIfCancellationRequested();
            await Task.CompletedTask;

            yield return rows[index];
        }
    }

    /// <summary>Does not turn a filtered delta into global validation of a disconnected malformed original.</summary>
    [Theory]
    [MemberData(nameof(DeltaCases))]
    public async Task ExecuteAsync_FilteredOldView_UsesTheExactReferenceForDisconnectedInvalidEdges(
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

        // WHY: The physical endpoint satisfies the real native FK while explicit graph admission
        // excludes it. This retains a logically dangling disconnected branch without bypassing DDL.
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeNodes` (`GraphId`,`Id`,`TenantId`,`Enabled`) VALUES (7,99,0,0);
            INSERT INTO `BulkComparisonEdges` (`Id`,`GraphId`,`Source`,`Target`)
            VALUES (11,7,1,2),(12,7,3,99)
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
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

        var graph = host
            .Graph<ComparisonGraph>()
            .InGraph(7L)
            .WithQueryOptions(options);

        var writer = graph.Mutations();
        var excludedTarget = await graph.ContainsNodeAsync(99L, cancellationToken);
        var selection = writer
            .ReachabilityDelta()
            .Sources(node => node.Key == 1L);

        var added = -1L;
        var removed = -1L;
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .WithReachabilityDelta(selection)
            .ExecuteAsync(
                (_, _) => Task.CompletedTask,
                async (effects, callbackCancellationToken) =>
                {
                    added = await effects.Reachability!.Added.LongCountAsync(callbackCancellationToken);
                    removed = await effects.Reachability.Removed.LongCountAsync(callbackCancellationToken);
                },
                cancellationToken));

        var commands = database.Probe.Commands;

        // Assert
        Assert.False(excludedTarget);
        Assert.Null(failure);
        Assert.Equal(0L, added);
        Assert.Equal(0L, removed);
        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains(
                "doka-graph-old-view",
                StringComparison.Ordinal));

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Retains old origin membership after a Host callback changes its output-query attribute.</summary>
    [Theory]
    [MemberData(nameof(DeltaCases))]
    public async Task ExecuteAsync_OldSelectedOrigins_SurviveChangedHostPredicateData(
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
            UPDATE `NativeNodes` SET `Payload` = 'eligible' WHERE `Id` = 1;
            INSERT INTO `BulkComparisonEdges` (`GraphId`,`Source`,`Target`) VALUES (7,1,2)
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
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

        var writer = host
            .Graph<ComparisonGraph>()
            .InGraph(7L)
            .WithQueryOptions(options)
            .Mutations();

        var selection = writer
            .ReachabilityDelta()

            // WHY: This projected selection is executed and awaited before the captured Host context leaves the test.
            // ReSharper disable once AccessToDisposedClosure
            .Sources(node => host
                .Set<NativeNode>()
                .Any(row =>
                    row.GraphId == 7L && row.Id == node.Key && row.Payload == "eligible"));

        List<long> added = [];
        List<long> removed = [];

        // Act
        await writer
            .WithReachabilityDelta(selection)
            .ExecuteAsync(
                async (group, callbackCancellationToken) =>
                {
                    await group.AddNamedEdgeAsync(12L, new EdgeInput<long>(1, 3), callbackCancellationToken);
                    await host
                        .Set<NativeNode>()
                        .Where(row => row.GraphId == 7L && row.Id == 1L)
                        .ExecuteUpdateAsync(
                            update => update.SetProperty(row => row.Payload, "blocked"),
                            callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    added = await effects.Reachability!
                        .Added
                        .Select(pair => pair.Target.Key)
                        .ToListAsync(callbackCancellationToken);

                    removed = await effects
                        .Reachability
                        .Removed
                        .Select(pair => pair.Target.Key)
                        .ToListAsync(callbackCancellationToken);
                },
                cancellationToken);

        // Assert
        Assert.Empty(added);
        Assert.Equal(new long[] { 2 }, removed);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<ComparisonEdge>()
            .ToTable("BulkComparisonEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<ComparisonEdge>()
            .Property(row => row.Token)
            .HasMaxLength(64)
            .HasDefaultValue("stored-token");

        model
            .Entity<ComparisonEdge>()
            .Property(row => row.Payload)
            .HasMaxLength(64)
            .HasDefaultValue("default")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<ComparisonEdge>()
            .Property(row => row.Amount)
            .HasDefaultValue(0L);

        model.HasGraph<ComparisonGraph>(graph =>
        {
            graph
                .HasIdentity("native.mutation-comparison")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .WhereSource(row => row.Enabled)
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<ComparisonEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target));
        });

        var key = GraphKey.Components(
            (BatchKey value) => new
            {
                value.Id,
                value.Token,
            },
            parts => new BatchKey(parts.Id, parts.Token));

        model.HasGraph<CompoundComparisonGraph>(graph =>
        {
            graph
                .HasIdentity("native.compound-mutation-comparison")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<ComparisonEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(
                    key,
                    row => new
                    {
                        row.Id,
                        row.Token,
                    })
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target)
                .HasData(
                    CompoundComparisonGraph.Data,
                    data => data
                        .Map(value => value.Payload, row => row.Payload)
                        .Map(value => value.Amount, row => row.Amount)));
        });
    }

    /// <summary>Declares a separate generated-edge comparison graph without changing Host entity inheritance.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ComparisonGraph : GraphAccess<long, long, long>;

    /// <summary>Declares a generated compound logical identity on the same unchanged Host entity.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CompoundComparisonGraph : GraphAccess<long, long, BatchKey>
    {
        internal static GraphData<BatchData> Data { get; } = new("native.compound-batch-data");
    }

    /// <summary>Retains both actual generated/produced logical identity components.</summary>
    /// <param name="Id">The native generated numeric component.</param>
    /// <param name="Token">The actual stored server-default component.</param>
    public readonly record struct BatchKey(
        long Id,
        string Token
    );

    /// <summary>Supplies explicitly mapped generated-edge data independently of correlation.</summary>
    /// <param name="Payload">The explicit stored payload.</param>
    /// <param name="Amount">The explicit numeric value.</param>
    public sealed record BatchData(
        string Payload,
        long Amount
    );

    /// <summary>Represents one independently generated authoritative edge.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ComparisonEdge
    {
        /// <summary>Gets or sets the native generated original identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the complete graph instance key.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the source node key.</summary>
        public long Source { get; set; }

        /// <summary>Gets or sets the target node key.</summary>
        public long Target { get; set; }

        /// <summary>Gets or sets the actual server-default logical identity component.</summary>
        public string Token { get; set; } = string.Empty;

        /// <summary>Gets or sets the explicitly supplied or native-default payload.</summary>
        public string Payload { get; set; } = string.Empty;

        /// <summary>Gets or sets the explicitly supplied or native-default amount.</summary>
        public long Amount { get; set; }
    }
}
