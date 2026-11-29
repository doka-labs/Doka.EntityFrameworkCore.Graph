namespace Doka.Graph.Providers.Tests;

/// <summary>Compares ordinary EF materialization with native Graph capture of a shared volatile scalar.</summary>
public sealed partial class ProviderVolatileProjectedInputTests
{
    private const int InputCount = 8;
    private static readonly double[] s_expectedProviderVolatileProjectedInput1 = [0.125d, 0.25d];
    private readonly ProviderDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public ProviderVolatileProjectedInputTests(
        ProviderDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Runs the same volatile carrier on both compilation and cached execution paths.</summary>
    public static TheoryData<string, bool> ProjectionCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Gets both public metadata-tag operators for each selected native target.</summary>
    public static TheoryData<string, bool> TagCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Reuses the same sampled native value in both logical payload fields of each input row.</summary>
    [Theory]
    [MemberData(nameof(ProjectionCases))]
    public async Task ToQueryString_SharedNativeVolatileProjection_RetainsOneSamplePerOriginalInputRow(
        string target,
        bool cached
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<VolatileContext>(options => new VolatileContext(
            new DbContextOptionsBuilder<VolatileContext>(options)
                .AddInterceptors(new NativeProjectionDiagnostics(_output))
                .LogTo(
                    message => _output.WriteLine(message),
                    [CoreEventId.QueryExecutionPlanned])
                .Options));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        host.Nodes.AddRange(new VolatileNode { Id = 1 }, new VolatileNode { Id = 2 });

        for (var index = 0; index < InputCount; index++)
        {
            host.Inputs.Add(new VolatileSeed { Id = index + 1 });
        }

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        long edgeOffset = cached
            ? 100
            : 0;

        var sampled = host
            .Inputs
            .OrderBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                Sample = EF.Functions.Random(),
            });

        var inputs = sampled.Select(row => new GraphDataInput<NamedEdgeInput<long, long>, VolatilePayload>(

            // WHY: Inputs intentionally change only between fully awaited executions to verify fresh parameter capture.
            // ReSharper disable once AccessToModifiedClosure
            new NamedEdgeInput<long, long>(row.Id + edgeOffset, new EdgeInput<long>(1, 2)),
            GraphValue.Specified(new VolatilePayload(row.Sample, row.Sample))));

        var operation = host
            .Graph<VolatileGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .WithData(VolatileGraph.Payload)
            .AddNamedEdgesFrom(inputs);

        if (cached)
        {
            _ = await operation.ExecuteAsync(cancellationToken);
            edgeOffset = 0;
        }

        // Act
        var ordinarySql = inputs.ToQueryString();
        var ordinary = await inputs.ToListAsync(cancellationToken);
        var receipt = await operation.ExecuteAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .Where(row => row.Id <= InputCount)
            .OrderBy(row => row.Id)
            .Select(row => new VolatilePayload(row.FirstSample, row.SameSample))
            .ToListAsync(cancellationToken);

        var privateTables = await CountInputTablesAsync(host, database.Target, cancellationToken);
        _output.WriteLine("Ordinary EF source SQL:\n{0}", ordinarySql);

        // Assert
        Assert.Equal(InputCount, ordinary.Count);
        Assert.All(ordinary, row => Assert.Equal(row.Data.Value.FirstSample, row.Data.Value.SameSample));
        Assert.Equal(new GraphAddBatchReceipt(InputCount, 0), receipt);
        Assert.Equal(InputCount, stored.Count);
        Assert.Equal(0L, privateTables);
        Assert.All(stored, row => Assert.Equal(row.FirstSample, row.SameSample));
        Assert.All(stored, row => Assert.InRange(row.FirstSample, 0d, 1d));
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Captures every source row when the original native projection contains only client constants.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_ConstantOnlyInput_PreservesMultiplicityWithoutAnOriginalScalarProjection(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<VolatileContext>(options => new VolatileContext(options));
        await PrepareAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var supplied = GraphValue.Specified(new VolatilePayload(0.25d, 0.25d));
        var inputs = host.Inputs.Select(row => new GraphDataInput<NamedEdgeInput<long, long>, VolatilePayload>(
            new NamedEdgeInput<long, long>(401L, new EdgeInput<long>(1, 2)),
            supplied));

        var operation = host
            .Graph<VolatileGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .WithData(VolatileGraph.Payload)
            .AddNamedEdgesFrom(inputs);

        // Act
        var ordinary = await inputs.ToListAsync(cancellationToken);
        var receipt = await operation.ExecuteAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .Select(row => new
            {
                row.Id,
                row.Source,
                row.Target,
                row.FirstSample,
                row.SameSample,
            })
            .ToListAsync(cancellationToken);

        var privateTables = await CountInputTablesAsync(host, database.Target, cancellationToken);

        // Assert
        Assert.Equal(InputCount, ordinary.Count);
        Assert.Equal(new GraphAddBatchReceipt(1, InputCount - 1), receipt);
        var edge = Assert.Single(stored);
        Assert.Equal(401L, edge.Id);
        Assert.Equal(1L, edge.Source);
        Assert.Equal(2L, edge.Target);
        Assert.Equal(0.25d, edge.FirstSample);
        Assert.Equal(edge.FirstSample, edge.SameSample);
        Assert.Equal(0L, privateTables);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Refreshes constant tuple parameters when the same native input query reuses its plan.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_CachedConstantInput_UsesCurrentKeyAndPayloadWithoutRetainingPreviousRequest(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<VolatileContext>(options => new VolatileContext(options));
        await PrepareAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        long key = 401;
        var supplied = GraphValue.Specified(new VolatilePayload(0.125d, 0.125d));
        var inputs = host.Inputs.Select(row => new GraphDataInput<NamedEdgeInput<long, long>, VolatilePayload>(

            // WHY: Inputs intentionally change only between fully awaited executions to verify fresh parameter capture.
            // ReSharper disable once AccessToModifiedClosure
            new NamedEdgeInput<long, long>(key, new EdgeInput<long>(1, 2)),

            // WHY: Inputs intentionally change only between fully awaited executions to verify fresh parameter capture.
            // ReSharper disable once AccessToModifiedClosure
            supplied));

        var operation = host
            .Graph<VolatileGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .WithData(VolatileGraph.Payload)
            .AddNamedEdgesFrom(inputs);

        var first = await operation.ExecuteAsync(cancellationToken);
        key = 402;
        supplied = GraphValue.Specified(new VolatilePayload(0.25d, 0.25d));

        // Act
        var second = await operation.ExecuteAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                row.FirstSample,
                row.SameSample,
            })
            .ToListAsync(cancellationToken);

        var privateTables = await CountInputTablesAsync(host, database.Target, cancellationToken);

        // Assert
        Assert.Equal(new GraphAddBatchReceipt(1, InputCount - 1), first);
        Assert.Equal(new GraphAddBatchReceipt(1, InputCount - 1), second);
        Assert.Equal(new long[] { 401, 402 }, stored.Select(row => row.Id));
        Assert.Equal(s_expectedProviderVolatileProjectedInput1, stored.Select(row => row.FirstSample));
        Assert.All(stored, row => Assert.Equal(row.FirstSample, row.SameSample));
        Assert.Equal(0L, privateTables);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Retains typed source construction when metadata tags follow the public input projection.</summary>
    [Theory]
    [MemberData(nameof(TagCases))]
    public async Task ToListAsync_TagsAfterInputProjection_PreserveNativeValuesAndPrivateCleanup(
        string target,
        bool callSite
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<VolatileContext>(options => new VolatileContext(options));
        await PrepareAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var source = VolatileInputs(host);
        var inputs = callSite
            ? source.TagWithCallSite()
            : source.TagWith("public-tag-after-input-projection");

        var operation = host
            .Graph<VolatileGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .WithData(VolatileGraph.Payload)
            .AddNamedEdgesFrom(inputs);

        // Act
        var oracle = await inputs.ToListAsync(cancellationToken);
        var receipt = await operation.ExecuteAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => new VolatilePayload(row.FirstSample, row.SameSample))
            .ToListAsync(cancellationToken);

        var privateTables = await CountInputTablesAsync(host, database.Target, cancellationToken);

        // Assert
        Assert.Equal(InputCount, oracle.Count);
        Assert.All(oracle, row => Assert.Equal(row.Data.Value.FirstSample, row.Data.Value.SameSample));
        Assert.Equal(new GraphAddBatchReceipt(InputCount, 0), receipt);
        Assert.Equal(InputCount, stored.Count);
        Assert.All(stored, row => Assert.Equal(row.FirstSample, row.SameSample));
        Assert.Equal(0L, privateTables);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Isolates native compiler publications for concurrent independent Host contexts.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task WhenAll_IndependentContexts_KeepTheirVolatileInputCaptureIsolated(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var firstDatabase = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var secondDatabase = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var first = firstDatabase.CreateContext<VolatileContext>(options => new VolatileContext(options));
        await using var second = secondDatabase.CreateContext<VolatileContext>(options => new VolatileContext(options));
        await PrepareAsync(first, cancellationToken);
        await PrepareAsync(second, cancellationToken);
        await using var firstTransaction = await first.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await using var secondTransaction = await second.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        // Act
        var observations = await Task.WhenAll(
            CaptureAsync(first, cancellationToken),
            CaptureAsync(second, cancellationToken));

        // Assert
        Assert.All(
            observations,
            rows =>
            {
                Assert.Equal(InputCount, rows.Count);
                Assert.All(rows, row => Assert.Equal(row.FirstSample, row.SameSample));
            });

        Assert.Same(firstTransaction, first.Database.CurrentTransaction);
        Assert.Same(secondTransaction, second.Database.CurrentTransaction);
    }

    private static async Task PrepareAsync(
        VolatileContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        host.Nodes.AddRange(new VolatileNode { Id = 1 }, new VolatileNode { Id = 2 });

        for (var index = 0; index < InputCount; index++)
        {
            host.Inputs.Add(new VolatileSeed { Id = index + 1 });
        }

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task<List<VolatilePayload>> CaptureAsync(
        VolatileContext host,
        CancellationToken cancellationToken
    )
    {
        var sampled = host
            .Inputs
            .OrderBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                Sample = EF.Functions.Random(),
            });

        var inputs = sampled.Select(row => new GraphDataInput<NamedEdgeInput<long, long>, VolatilePayload>(
            new NamedEdgeInput<long, long>(row.Id, new EdgeInput<long>(1, 2)),
            GraphValue.Specified(new VolatilePayload(row.Sample, row.Sample))));

        _ = await host
            .Graph<VolatileGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .WithData(VolatileGraph.Payload)
            .AddNamedEdgesFrom(inputs)
            .ExecuteAsync(cancellationToken);

        return await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => new VolatilePayload(row.FirstSample, row.SameSample))
            .ToListAsync(cancellationToken);
    }

    private sealed class NativeProjectionDiagnostics
        : DbCommandInterceptor
    {
        private readonly ITestOutputHelper _output;

        public NativeProjectionDiagnostics(
            ITestOutputHelper output
        )
        {
            _output = output;
        }

        /// <inheritdoc />
        public override DbCommand CommandInitialized(
            CommandEndEventData eventData,
            DbCommand result
        )
        {
            _output.WriteLine("Actual EF native command:\n{0}", result.CommandText);

            return result;
        }
    }

    private sealed class VolatileContext : DbContext
    {
        public VolatileContext(
            DbContextOptions<VolatileContext> options
        )
            : base(options) { }

        internal DbSet<VolatileNode> Nodes => Set<VolatileNode>();
        internal DbSet<VolatileEdge> Edges => Set<VolatileEdge>();
        internal DbSet<VolatileSeed> Inputs => Set<VolatileSeed>();

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            var nodes = model.Entity<VolatileNode>();
            nodes
                .ToTable("VolatileNodes")
                .HasKey(row => row.Id);

            nodes
                .Property(row => row.Id)
                .ValueGeneratedNever();

            var edges = model.Entity<VolatileEdge>();
            edges
                .ToTable("VolatileEdges")
                .HasKey(row => row.Id);

            edges
                .Property(row => row.Id)
                .ValueGeneratedNever();

            var inputs = model.Entity<VolatileSeed>();
            inputs
                .ToTable("VolatileInputs")
                .HasKey(row => row.Id);

            inputs
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .HasDbFunction(() => CancellationSample())
                .HasName("graph_input_cancel_sample");

            model.HasGraph<VolatileGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.shared-volatile-input")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<VolatileNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<VolatileEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target)
                    .HasData(
                        VolatileGraph.Payload,
                        data => data
                            .Map(value => value.FirstSample, row => row.FirstSample)
                            .Map(value => value.SameSample, row => row.SameSample)));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class VolatileGraph : GraphAccess<long, long, long>
    {
        internal static GraphData<VolatilePayload> Payload { get; } = new("providers.shared-volatile-payload");
    }

    private sealed record VolatilePayload(
        double FirstSample,
        double SameSample
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class VolatileNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class VolatileEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
        public double FirstSample { get; set; }
        public double SameSample { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class VolatileSeed
    {
        public long Id { get; set; }
    }
}
