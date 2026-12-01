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
    /// For every node and edge key type, the edge's private proofs initialize over the saved rows, its version is readable, an availability
    /// extension writes one graph-owned window, a removal guarded by the read version removes the edge and its
    /// window, and a repeated removal finds the edge already absent.
    /// </summary>
    [Theory]
    [MemberData(nameof(KeyTypes))]
    public Task RemoveAsync_NodeKeyType_RunsTheProofFeatureAndLifecycleSequence(
        string target,
        string type
    ) => type switch
    {
        "sbyte" => RunAsync<sbyte>(target, -3, 4, 5, null),
        "byte" => RunAsync<byte>(target, 3, 250, 251, null),
        "short" => RunAsync<short>(target, -300, 400, 401, null),
        "ushort" => RunAsync<ushort>(target, 300, 65000, 65001, null),
        "int" => RunAsync(target, -70000, 80000, 80001, null),
        "uint" => RunAsync<uint>(target, 70000, 4000000000, 4000000001, null),
        "long" => RunAsync(target, -9000000000L, 9000000000L, 9000000001L, null),
        "ulong" => RunAsync(target, 9000000000UL, 18000000000000000000UL, 18000000000000000001UL, null),
        "decimal" => RunAsync(target, 1.25m, 2.5m, 3.75m, "decimal(10,2)"),
        "string" => RunAsync(target, "first", "second", "edge", "varchar(32)"),
        "bytes" => RunAsync<byte[]>(target, [1, 2], [3, 4, 5], [6], "varbinary(16)"),
        "char" => RunAsync(target, 'a', 'b', 'c', null),
        "int-in-bigint" => RunAsync(target, -70000, 80000, 80001, "bigint"),
        "short-in-int" => RunAsync<short>(target, -300, 400, 401, "int"),
        "sbyte-in-smallint" => RunAsync<sbyte>(target, -3, 4, 5, "smallint"),
        "long-in-int" => RunAsync(target, -70000L, 80000L, 80001L, "int"),
        "int-in-smallint" => RunAsync(target, -300, 400, 401, "smallint"),
        "ushort-in-int-unsigned" => RunAsync<ushort>(target, 300, 65000, 65001, "int unsigned"),
        "byte-in-smallint-unsigned" => RunAsync<byte>(target, 3, 250, 251, "smallint unsigned"),
        "uint-in-bigint-unsigned" => RunAsync<uint>(target, 70000, 4000000000, 4000000001, "bigint unsigned"),
        "bytes-binary16" => RunAsync(target, Bytes16(1), Bytes16(2), Bytes16(3), "binary(16)"),
        "integer-alias" => RunAsync(target, -70000, 80000, 80001, "integer"),
        "numeric-alias" => RunAsync(target, 1.25m, 2.5m, 3.75m, "numeric(10,2)"),
        _ => RunAsync(
            target,
            Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"),
            Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7"),
            Guid.Parse("1b4e28ba-2fa1-11d2-883f-0016d3cca427"),
            null),
    };

    /// <summary>
    /// A BIT key column is not a physically seekable store type, so private proofs over it have no qualified route;
    /// initialization is rejected before it writes any proof row.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InitializePrivateProofsAsync_BitKey_IsRejectedBeforeWriting(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure<ulong>(model, "bit(64)"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => context
            .Graph<MatrixGraph<ulong>>()
            .InGraph(7L)
            .Structural()
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(
            0L,
            await context
                .Database
                .SqlQueryRaw<long>("SELECT COUNT(*) AS `Value` FROM `MatrixEdgeProofs`")
                .SingleAsync(cancellationToken));
    }

    private static byte[] Bytes16(
        byte last
    )
    {
        var bytes = new byte[16];
        bytes[0] = 0xAB;
        bytes[15] = last;

        return bytes;
    }

    private async Task RunAsync<TKey>(
        string target,
        TKey first,
        TKey second,
        TKey edgeKey,
        string? columnType
    )
        where TKey : notnull
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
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

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<MatrixGraph<TKey>>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        // Act
        var edge = graph
            .Mutations()
            .Edge(edgeKey);

        var extended = await edge.Availability.ExtendAsync(
            GraphWindowSet.Create([new GraphTimeWindow(s_start, s_start.AddHours(1))]),
            cancellationToken);

        var windows = await context
            .Set<MatrixWindow<TKey>>()
            .CountAsync(cancellationToken);

        var version = await edge.ReadVersionAsync(cancellationToken);
        var removed = await edge
            .IfVersion(version)
            .RemoveAsync(cancellationToken);

        var repeated = await edge.RemoveAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, extended.Outcome);
        Assert.Equal(1, windows);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(GraphRemoveOutcome.AlreadyAbsent, repeated.Outcome);
        Assert.Equal(
            0,
            await context
                .Set<MatrixEdge<TKey>>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            0,
            await context
                .Set<MatrixWindow<TKey>>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            2,
            await context
                .Set<MatrixNode<TKey>>()
                .CountAsync(cancellationToken));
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
