namespace Doka.Graph.Providers.Tests;

/// <summary>Compares ordinary EF materialization with native Graph capture of a shared volatile scalar.</summary>
public sealed partial class ProviderVolatileProjectedInputTests
{
    private const int InputCount = 8;
    private static readonly double[] s_expectedProviderVolatileProjectedInput1 = new[] { 0.125d, 0.25d };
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

            foreach (var target in ProviderTarget.Selected())
            {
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

            foreach (var target in ProviderTarget.Selected())
            {
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Reuses the same sampled native value in both logical payload fields of each input row.</summary>
    [Theory]
    [MemberData(nameof(ProjectionCases))]
    public async Task SharedNativeVolatileProjectionRetainsOneSamplePerOriginalInputRow(
        string target,
        bool cached
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token, initializeSchema: false);
        await using var host = database.CreateContext<VolatileContext>(options => new VolatileContext(
            new DbContextOptionsBuilder<VolatileContext>(options)
                .AddInterceptors(new NativeProjectionDiagnostics(_output))
                .LogTo(
                    message => _output.WriteLine(message),
                    [CoreEventId.QueryExecutionPlanned])
                .Options));

        await host.Database.EnsureCreatedAsync(token);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        host.Nodes.AddRange(new VolatileNode { Id = 1 }, new VolatileNode { Id = 2 });

        for (var index = 0; index < InputCount; index++)
        {
            host.Inputs.Add(new VolatileSeed { Id = index + 1 });
        }

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, token);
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
            _ = await operation.ExecuteAsync(token);
            edgeOffset = 0;
        }

        // Act
        var ordinarySql = inputs.ToQueryString();
        var ordinary = await inputs.ToListAsync(token);
        var receipt = await operation.ExecuteAsync(token);
        var stored = await host
            .Edges
            .AsNoTracking()
            .Where(row => row.Id <= InputCount)
            .OrderBy(row => row.Id)
            .Select(row => new VolatilePayload(row.FirstSample, row.SameSample))
            .ToListAsync(token);

        var privateTables = await CountInputTablesAsync(host, database.Target, token);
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
    public async Task ConstantOnlyInputPreservesMultiplicityWithoutAnOriginalScalarProjection(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token, initializeSchema: false);
        await using var host = database.CreateContext<VolatileContext>(options => new VolatileContext(options));
        await PrepareAsync(host, token);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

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
        var ordinary = await inputs.ToListAsync(token);
        var receipt = await operation.ExecuteAsync(token);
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
            .ToListAsync(token);

        var privateTables = await CountInputTablesAsync(host, database.Target, token);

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
    public async Task CachedConstantInputUsesCurrentKeyAndPayloadWithoutRetainingPreviousRequest(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token, initializeSchema: false);
        await using var host = database.CreateContext<VolatileContext>(options => new VolatileContext(options));
        await PrepareAsync(host, token);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        long key = 401;
        var supplied = GraphValue.Specified(new VolatilePayload(0.125d, 0.125d));
        var inputs = host.Inputs.Select(row => new GraphDataInput<NamedEdgeInput<long, long>, VolatilePayload>(
            new NamedEdgeInput<long, long>(key, new EdgeInput<long>(1, 2)),
            supplied));

        var operation = host
            .Graph<VolatileGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .WithData(VolatileGraph.Payload)
            .AddNamedEdgesFrom(inputs);

        var first = await operation.ExecuteAsync(token);
        key = 402;
        supplied = GraphValue.Specified(new VolatilePayload(0.25d, 0.25d));

        // Act
        var second = await operation.ExecuteAsync(token);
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
            .ToListAsync(token);

        var privateTables = await CountInputTablesAsync(host, database.Target, token);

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
    public async Task TagsAfterInputProjectionPreserveNativeValuesAndPrivateCleanup(
        string target,
        bool callSite
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, token, initializeSchema: false);
        await using var host = database.CreateContext<VolatileContext>(options => new VolatileContext(options));
        await PrepareAsync(host, token);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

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
        var oracle = await inputs.ToListAsync(token);
        var receipt = await operation.ExecuteAsync(token);
        var stored = await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => new VolatilePayload(row.FirstSample, row.SameSample))
            .ToListAsync(token);

        var privateTables = await CountInputTablesAsync(host, database.Target, token);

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
    public async Task IndependentContextsKeepTheirVolatileInputCaptureIsolated(
        string target
    )
    {
        // Arrange
        var token = TestContext.Current.CancellationToken;
        await using var firstDatabase = await _fixture.CreateAsync(target, token, initializeSchema: false);
        await using var secondDatabase = await _fixture.CreateAsync(target, token, initializeSchema: false);
        await using var first = firstDatabase.CreateContext<VolatileContext>(options => new VolatileContext(options));
        await using var second = secondDatabase.CreateContext<VolatileContext>(options => new VolatileContext(options));
        await PrepareAsync(first, token);
        await PrepareAsync(second, token);
        await using var firstTransaction = await first.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        await using var secondTransaction = await second.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            token);

        // Act
        var observations = await Task.WhenAll(CaptureAsync(first, token), CaptureAsync(second, token));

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
        CancellationToken token
    )
    {
        await host.Database.EnsureCreatedAsync(token);
        await using var transaction = await host.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        host.Nodes.AddRange(new VolatileNode { Id = 1 }, new VolatileNode { Id = 2 });

        for (var index = 0; index < InputCount; index++)
        {
            host.Inputs.Add(new VolatileSeed { Id = index + 1 });
        }

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, token);
        host.ChangeTracker.Clear();
        await transaction.CommitAsync(token);
    }

    private static async Task<List<VolatilePayload>> CaptureAsync(
        VolatileContext host,
        CancellationToken token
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
            .ExecuteAsync(token);

        return await host
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Select(row => new VolatilePayload(row.FirstSample, row.SameSample))
            .ToListAsync(token);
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

    private sealed class VolatileGraph : GraphAccess<long, long, long>
    {
        internal static GraphData<VolatilePayload> Payload { get; } = new("providers.shared-volatile-payload");
    }

    private sealed record VolatilePayload(
        double FirstSample,
        double SameSample
    );

    private sealed class VolatileNode
    {
        public long Id { get; set; }
    }

    private sealed class VolatileEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
        public double FirstSample { get; set; }
        public double SameSample { get; set; }
    }

    private sealed class VolatileSeed
    {
        public long Id { get; set; }
    }
}
