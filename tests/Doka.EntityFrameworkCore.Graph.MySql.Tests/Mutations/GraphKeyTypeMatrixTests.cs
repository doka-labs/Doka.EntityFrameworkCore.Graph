namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Runs the same proof, feature and lifecycle sequence for every supported node and edge key type.</summary>
public sealed class GraphKeyTypeMatrixTests
{
    private static readonly DateTime s_start = new(
        2026,
        11,
        2,
        10,
        0,
        0,
        DateTimeKind.Utc);

    private readonly GraphDatabaseFixture _fixture;

    public GraphKeyTypeMatrixTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, string> KeyTypes()
    {
        var cases = new TheoryData<string, string>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            foreach (var type in new[]
                {
                    "sbyte",
                    "byte",
                    "short",
                    "ushort",
                    "int",
                    "uint",
                    "long",
                    "ulong",
                    "bit",
                    "decimal",
                    "string",
                    "bytes",
                    "guid",
                    "integer-alias",
                    "numeric-alias",
                    "char",
                    "int-in-bigint",
                    "short-in-int",
                    "sbyte-in-smallint",
                    "long-in-int",
                    "int-in-smallint",
                    "ushort-in-int-unsigned",
                    "byte-in-smallint-unsigned",
                    "uint-in-bigint-unsigned",
                    "bytes-binary16",
                })
            {
                cases.Add(target, type);
            }
        }

        return cases;
    }

    /// <summary>
    /// For each key type, private proofs initialize over saved rows, the edge version is readable,
    /// an availability extension writes one graph-owned window, a removal guarded by the read version removes the edge
    /// and its window, and a repeated removal finds the edge already absent.
    /// </summary>
    [Theory]
    [MemberData(nameof(KeyTypes))]
    public async Task RemoveAsync_NodeKeyType_RunsTheProofFeatureAndLifecycleSequence(
        string target,
        string type
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scenario = await ArrangeAsync(target, type, cancellationToken);

        // Act
        var outcome = await scenario.RunLifecycleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, outcome.Extended);
        Assert.Equal(1, outcome.WindowsAfterExtension);
        Assert.Equal(GraphRemoveOutcome.Removed, outcome.Removed);
        Assert.Equal(GraphRemoveOutcome.AlreadyAbsent, outcome.Repeated);
        Assert.Equal(0, outcome.RemainingEdges);
        Assert.Equal(0, outcome.RemainingWindows);
        Assert.Equal(2, outcome.RemainingNodes);
    }

    private Task<ILifecycleScenario> ArrangeAsync(
        string target,
        string type,
        CancellationToken cancellationToken
    ) => type switch
    {
        "sbyte" => ArrangeAsync<sbyte>(target, -3, 4, 5, null, cancellationToken),
        "byte" => ArrangeAsync<byte>(target, 3, 250, 251, null, cancellationToken),
        "short" => ArrangeAsync<short>(target, -300, 400, 401, null, cancellationToken),
        "ushort" => ArrangeAsync<ushort>(target, 300, 65000, 65001, null, cancellationToken),
        "int" => ArrangeAsync(target, -70000, 80000, 80001, null, cancellationToken),
        "uint" => ArrangeAsync<uint>(target, 70000, 4000000000, 4000000001, null, cancellationToken),
        "long" => ArrangeAsync(target, -9000000000L, 9000000000L, 9000000001L, null, cancellationToken),
        "bit" => ArrangeAsync(target, 1UL, 2UL, ulong.MaxValue, "bit(64)", cancellationToken),
        "ulong" => ArrangeAsync(
            target,
            9000000000UL,
            18000000000000000000UL,
            18000000000000000001UL,
            null,
            cancellationToken),
        "decimal" => ArrangeAsync(target, 1.25m, 2.5m, 3.75m, "decimal(10,2)", cancellationToken),
        "string" => ArrangeAsync(target, "first", "second", "edge", "varchar(32)", cancellationToken),
        "bytes" => ArrangeAsync<byte[]>(target, [1, 2], [3, 4, 5], [6], "varbinary(16)", cancellationToken),
        "char" => ArrangeAsync(target, 'a', 'b', 'c', null, cancellationToken),
        "int-in-bigint" => ArrangeAsync(target, -70000, 80000, 80001, "bigint", cancellationToken),
        "short-in-int" => ArrangeAsync<short>(target, -300, 400, 401, "int", cancellationToken),
        "sbyte-in-smallint" => ArrangeAsync<sbyte>(target, -3, 4, 5, "smallint", cancellationToken),
        "long-in-int" => ArrangeAsync(target, -70000L, 80000L, 80001L, "int", cancellationToken),
        "int-in-smallint" => ArrangeAsync(target, -300, 400, 401, "smallint", cancellationToken),
        "ushort-in-int-unsigned" => ArrangeAsync<ushort>(target, 300, 65000, 65001, "int unsigned", cancellationToken),
        "byte-in-smallint-unsigned" => ArrangeAsync<byte>(target, 3, 250, 251, "smallint unsigned", cancellationToken),
        "uint-in-bigint-unsigned" => ArrangeAsync<uint>(
            target,
            70000,
            4000000000,
            4000000001,
            "bigint unsigned",
            cancellationToken),
        "bytes-binary16" => ArrangeAsync(target, Bytes16(1), Bytes16(2), Bytes16(3), "binary(16)", cancellationToken),
        "integer-alias" => ArrangeAsync(target, -70000, 80000, 80001, "integer", cancellationToken),
        "numeric-alias" => ArrangeAsync(target, 1.25m, 2.5m, 3.75m, "numeric(10,2)", cancellationToken),
        _ => ArrangeAsync(
            target,
            Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"),
            Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7"),
            Guid.Parse("1b4e28ba-2fa1-11d2-883f-0016d3cca427"),
            null,
            cancellationToken),
    };

    private static byte[] Bytes16(
        byte last
    )
    {
        var bytes = new byte[16];
        bytes[0] = 0xAB;
        bytes[15] = last;

        return bytes;
    }

    private async Task<ILifecycleScenario> ArrangeAsync<TKey>(
        string target,
        TKey first,
        TKey second,
        TKey edgeKey,
        string? columnType,
        CancellationToken cancellationToken
    )
        where TKey : notnull
    {
        var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure<TKey>(model, columnType),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        // WHY: Private proofs make every Host save of graph rows a proof-guarded save, so the seed initializes the
        // proofs first and saves its rows through the Host-proof save.
        await using (var seed = database.CreateContext())
        {
            await using (var initialization = await seed.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken))
            {
                await seed
                    .Graph<MatrixGraph<TKey>>()
                    .InGraph(7L)
                    .Structural()
                    .Maintenance()
                    .InitializePrivateProofsAsync(cancellationToken);

                await initialization.CommitAsync(cancellationToken);
            }

            await using var save = await seed.Database.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);

            seed.Add(
                new MatrixNode<TKey>
                {
                    Id = 1,
                    Code = first,
                });

            seed.Add(
                new MatrixNode<TKey>
                {
                    Id = 2,
                    Code = second,
                });

            seed.Add(
                new MatrixEdge<TKey>
                {
                    Id = edgeKey,
                    From = first,
                    To = second,
                });

            await seed.SaveGraphHostChangesAsync(seed.SaveChangesAsync, cancellationToken);
            await save.CommitAsync(cancellationToken);
        }

        var context = database.CreateContext();
        var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<MatrixGraph<TKey>>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        return new LifecycleScenario<TKey>(database, context, transaction, graph, edgeKey);
    }

    private static void Configure<TKey>(
        ModelBuilder model,
        string? columnType
    )
        where TKey : notnull
    {
        var node = model
            .Entity<MatrixNode<TKey>>()
            .ToTable("MatrixNodes")
            .UseStorageEngine("InnoDB");

        node.HasKey(row => row.Id);
        node
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var edge = model
            .Entity<MatrixEdge<TKey>>()
            .ToTable("MatrixEdges")
            .UseStorageEngine("InnoDB");

        edge.HasKey(row => row.Id);
        edge
            .Property(row => row.Id)
            .ValueGeneratedNever();

        if (columnType is not null)
        {
            node
                .Property(row => row.Code)
                .HasColumnType(columnType);

            edge
                .Property(row => row.From)
                .HasColumnType(columnType);

            edge
                .Property(row => row.To)
                .HasColumnType(columnType);

            edge
                .Property(row => row.Id)
                .HasColumnType(columnType);
        }

        var window = model
            .Entity<MatrixWindow<TKey>>()
            .ToTable("MatrixWindows")
            .UseStorageEngine("InnoDB");

        window.HasKey(row => row.Id);

        if (columnType is not null)
        {
            window
                .Property(row => row.EdgeId)
                .HasColumnType(columnType);
        }

        model.HasGraph<MatrixGraph<TKey>>(graph =>
        {
            graph
                .HasIdentity("key.type.matrix")
                .IsDirected()
                .IsMultigraph()
                .FixedInstance(7L)
                .PrivateInstanceProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("MatrixInstanceProofs"));

            graph.Nodes<MatrixNode<TKey>>(source => source.HasNodeKey(row => row.Code));
            graph.Edges<MatrixEdge<TKey>>(source => source
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("MatrixEdgeProofs"))
                .Validity(validity => validity
                    .MultipleIntervals()
                    .Intervals<MatrixWindow<TKey>>(owned => owned
                        .GraphOwnedRows()
                        .HasEdgeKey(row => row.EdgeId)
                        .HasWindow(row => row.Start, row => row.End))));
        });
    }

    /// <summary>Runs the proof, feature and lifecycle sequence of one key type and reads its final state.</summary>
    private interface ILifecycleScenario : IAsyncDisposable
    {
        Task<LifecycleOutcome> RunLifecycleAsync(
            CancellationToken cancellationToken
        );
    }

    private sealed record LifecycleOutcome(
        GraphChangeOutcome Extended,
        int WindowsAfterExtension,
        GraphRemoveOutcome Removed,
        GraphRemoveOutcome Repeated,
        int RemainingEdges,
        int RemainingWindows,
        int RemainingNodes
    );

    /// <summary>Owns the database, context and transaction of one key-type case until the test ends.</summary>
    private sealed class LifecycleScenario<TKey> : ILifecycleScenario
        where TKey : notnull
    {
        private readonly NativeContext _context;
        private readonly NativeDatabase _database;
        private readonly TKey _edgeKey;
        private readonly GraphScope<long, TKey, TKey> _graph;
        private readonly IDbContextTransaction _transaction;

        internal LifecycleScenario(
            NativeDatabase database,
            NativeContext context,
            IDbContextTransaction transaction,
            GraphScope<long, TKey, TKey> graph,
            TKey edgeKey
        )
        {
            _database = database;
            _context = context;
            _transaction = transaction;
            _graph = graph;
            _edgeKey = edgeKey;
        }

        public async Task<LifecycleOutcome> RunLifecycleAsync(
            CancellationToken cancellationToken
        )
        {
            var edge = _graph
                .Mutations()
                .Edge(_edgeKey);

            var extended = await edge.Availability.ExtendAsync(
                GraphWindowSet.Create([new GraphTimeWindow(s_start, s_start.AddHours(1))]),
                cancellationToken);

            var windows = await _context
                .Set<MatrixWindow<TKey>>()
                .CountAsync(cancellationToken);

            var version = await edge.ReadVersionAsync(cancellationToken);
            var removed = await edge
                .IfVersion(version)
                .RemoveAsync(cancellationToken);

            var repeated = await edge.RemoveAsync(cancellationToken);

            var remainingEdges = await _context
                .Set<MatrixEdge<TKey>>()
                .CountAsync(cancellationToken);

            var remainingWindows = await _context
                .Set<MatrixWindow<TKey>>()
                .CountAsync(cancellationToken);

            var remainingNodes = await _context
                .Set<MatrixNode<TKey>>()
                .CountAsync(cancellationToken);

            return new LifecycleOutcome(
                extended.Outcome,
                windows,
                removed.Outcome,
                repeated.Outcome,
                remainingEdges,
                remainingWindows,
                remainingNodes);
        }

        public async ValueTask DisposeAsync()
        {
            await _transaction.DisposeAsync();
            await _context.DisposeAsync();
            await _database.DisposeAsync();
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MatrixGraph<TKey> : GraphAccess<long, TKey, TKey>
        where TKey : notnull;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MatrixNode<TKey>
        where TKey : notnull
    {
        public long Id { get; set; }
        public TKey Code { get; set; } = default!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MatrixEdge<TKey>
        where TKey : notnull
    {
        public TKey Id { get; set; } = default!;
        public TKey From { get; set; } = default!;
        public TKey To { get; set; } = default!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MatrixWindow<TKey>
        where TKey : notnull
    {
        public long Id { get; set; }
        public TKey EdgeId { get; set; } = default!;
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
    }
}
