namespace Doka.Graph.Providers.Tests;

/// <summary>Compares complete rowwise and bundled generated readback, including compound logical identities.</summary>
public sealed class ProviderGeneratedBatchComparisonTests
{
    private readonly ProviderDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public ProviderGeneratedBatchComparisonTests(
        ProviderDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Gets plain/typed input and both real readback strategies for every selected native target.</summary>
    public static TheoryData<string, bool, bool> Cases
    {
        get
        {
            var data = new TheoryData<string, bool, bool>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                data.Add(target.Alias, false, false);
                data.Add(target.Alias, false, true);
                data.Add(target.Alias, true, false);
                data.Add(target.Alias, true, true);
            }

            return data;
        }
    }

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
                            GraphValue.Specified<BatchData>(new BatchData("same", 17)))));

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

    /// <summary>Restores an earlier completed native batch when a later input fails endpoint admission.</summary>
    [Theory]
    [MemberData(
        nameof(ProviderMutationComparisonTests.Strategies),
        MemberType = typeof(ProviderMutationComparisonTests))]
    public async Task ExecuteAsync_FailureAfterACompletedBatch_RestoresTheCompletePrefix(
        string target,
        bool bundled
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

        host.Nodes.AddRange(new BatchNode { Id = 1 }, new BatchNode { Id = 2 });
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var rows = Enumerable
            .Range(0, 17)
            .Select(index => new EdgeInput<long>(
                1,
                index == 16
                    ? 999
                    : 2));

        var operation = host
            .Graph<BatchGraph>()
            .InGraph(1L)
            .WithQueryOptions(Options(bundled))
            .Mutations()
            .CreateEdges(rows);

        // Act
        var failure = await Record.ExceptionAsync(() => operation.ExecuteAsync(cancellationToken));
        var actual = await host
            .Edges
            .AsNoTracking()
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphReferenceException>(failure);
        Assert.Equal(0, actual);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private static GraphQueryOptions Options(
        bool bundled
    ) => new()
    {
        Algorithms = new GraphAlgorithmOptions
        {
            MutationComparison = new GraphMutationComparisonOptions
            {
                GeneratedCapture = bundled
                    ? GraphGeneratedCaptureStrategy.BundledReadback
                    : GraphGeneratedCaptureStrategy.Rowwise,
            },
        },
    };

    /// <summary>Retains exact filtered-source fallback instead of validating an unrelated malformed branch.</summary>
    [Theory]
    [MemberData(
        nameof(ProviderMutationComparisonTests.Strategies),
        MemberType = typeof(ProviderMutationComparisonTests))]
    public async Task ExecuteAsync_FilteredDeltaSource_DoesNotReadADisconnectedInvalidBranch(
        string target,
        bool reconstruct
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

        // WHY: The physical endpoint satisfies the installed FK while graph admission excludes it.
        host.Nodes.AddRange(
            new BatchNode { Id = 1 },
            new BatchNode { Id = 2 },
            new BatchNode { Id = 3 },
            new BatchNode
            {
                Id = 99,
                Enabled = false,
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var insert = database.Target.IsSqlServer
            ? "INSERT INTO [BatchEdges] ([Source],[Target]) VALUES (1,2),(3,99)"
            : "INSERT INTO \"BatchEdges\" (\"Source\",\"Target\") VALUES (1,2),(3,99)";

        await host.Database.ExecuteSqlRawAsync(insert, cancellationToken);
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
            .Graph<BatchGraph>()
            .InGraph(1L)
            .WithQueryOptions(options);

        var writer = graph.Mutations();
        var excludedTarget = await graph.ContainsNodeAsync(99L, cancellationToken);
        var selection = writer
            .ReachabilityDelta()
            .Sources(node => node.Key == 1L);

        var added = -1L;
        var removed = -1L;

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

        // Assert
        Assert.False(excludedTarget);
        Assert.Null(failure);
        Assert.Equal(0L, added);
        Assert.Equal(0L, removed);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private sealed class BatchContext : DbContext
    {
        public BatchContext(
            DbContextOptions<BatchContext> options
        )
            : base(options) { }

        internal DbSet<BatchNode> Nodes => Set<BatchNode>();
        internal DbSet<BatchEdge> Edges => Set<BatchEdge>();

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<BatchNode>()
                .ToTable("BatchNodes")
                .HasKey(row => row.Id);

            model
                .Entity<BatchNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<BatchEdge>()
                .ToTable("BatchEdges")
                .HasKey(row => row.Id);

            model
                .Entity<BatchEdge>()
                .Property(row => row.Token)
                .HasMaxLength(64)
                .HasDefaultValue("stored-token");

            model
                .Entity<BatchEdge>()
                .Property(row => row.Payload)
                .HasMaxLength(64)
                .HasDefaultValue("default");

            model
                .Entity<BatchEdge>()
                .Property(row => row.Amount)
                .HasDefaultValue(0L);

            var key = GraphKey.Components(
                (BatchKey value) => new
                {
                    value.Id,
                    value.Token,
                },
                parts => new BatchKey(parts.Id, parts.Token));

            model.HasGraph<BatchGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.generated-batch")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<BatchNode>(node => node
                    .WhereSource(row => row.Enabled)
                    .HasNodeKey(row => row.Id));

                graph.Edges<BatchEdge>(edge => edge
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
                        BatchGraph.Data,
                        data => data
                            .Map(value => value.Payload, row => row.Payload)
                            .Map(value => value.Amount, row => row.Amount)));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class BatchGraph : GraphAccess<long, long, BatchKey>
    {
        internal static GraphData<BatchData> Data { get; } = new("providers.batch-data");
    }

    private readonly record struct BatchKey(
        long Id,
        string Token
    );

    private sealed record BatchData(
        string Payload,
        long Amount
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class BatchNode
    {
        public long Id { get; set; }
        public bool Enabled { get; set; } = true;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class BatchEdge
    {
        public long Id { get; set; }
        public string Token { get; set; } = string.Empty;
        public long Source { get; set; }
        public long Target { get; set; }
        public string Payload { get; set; } = string.Empty;
        public long Amount { get; set; }
    }
}
