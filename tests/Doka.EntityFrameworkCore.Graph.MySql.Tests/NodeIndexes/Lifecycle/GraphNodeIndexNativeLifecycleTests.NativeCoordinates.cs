namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNodeIndexNativeLifecycleTests
{
    /// <summary>Checks native ordered boundaries and a virtual node coordinate on the same connection.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task RefreshAsync_NativeCoordinates_PreservesBinaryDecimalAndClockBoundaries(
        string target,
        bool fixedWidth
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureNativeCoordinates(model, fixedWidth),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO CoordinateRows (Id, Bits, Amount, Recorded) VALUES
                ('a', X'8000', 1.230001, '2026-04-15 01:02:03.123457'),
                ('b', X'7FFF', 1.230000, '2026-04-15 01:02:03.123456')
            """,
            cancellationToken);

        var graph = context
            .Graph<CoordinateGraph>()
            .InGraph(7L);

        var time = new DateTime(
            2026,
            4,
            15,
            1,
            2,
            3,
            123,
            456,
            DateTimeKind.Utc);

        // Act
        using var bits = await graph
            .OrderedIndex<byte[]>("bits")
            .RefreshAsync(cancellationToken);

        using var amounts = await graph
            .OrderedIndex<decimal>("amount")
            .RefreshAsync(cancellationToken);

        using var clocks = await graph
            .OrderedIndex<DateTime>("clock")
            .RefreshAsync(cancellationToken);

        var binaryLower = await bits.LowerBoundAsync([0x7F, 0xFF], cancellationToken);
        var binaryUpper = await bits.UpperBoundAsync([0x7F, 0xFF], cancellationToken);
        var amountLower = await amounts.LowerBoundAsync(1.23m, cancellationToken);
        var amountUpper = await amounts.UpperBoundAsync(1.23m, cancellationToken);
        var timeLower = await clocks.LowerBoundAsync(time, cancellationToken);
        var timeUpper = await clocks.UpperBoundAsync(time, cancellationToken);

        // Assert
        var first = new CoordinateKey("node", "b");
        var second = new CoordinateKey("node", "a");
        Assert.Equal(first, binaryLower?.Reference.Key);
        Assert.Equal(second, binaryUpper?.Reference.Key);
        Assert.Equal(new byte[] { 0x80, 0 }, binaryUpper?.SortKey);
        Assert.Equal(first, amountLower?.Reference.Key);
        Assert.Equal(second, amountUpper?.Reference.Key);
        Assert.Equal(1.230001m, amountUpper?.SortKey);
        Assert.Equal(first, timeLower?.Reference.Key);
        Assert.Equal(second, timeUpper?.Reference.Key);
        Assert.Equal(time.AddTicks(10), timeUpper?.SortKey);
    }

    /// <summary>Rejects a drifted endpoint collation before allocating an incompatible workspace.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task QualifyWorkspaceCoordinateAsync_NativeCoordinates_RejectsDifferentEndpointCollations(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureNativeCoordinates(model, fixedWidth: false, filtered: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE CoordinateEdges MODIFY Destination varchar(16) COLLATE utf8mb4_bin NOT NULL
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var expectedDomain = await context
            .Database
            .SqlQueryRaw<string>("SELECT CONCAT(@@character_set_connection, '/', @@collation_connection) AS `Value`")
            .SingleAsync(cancellationToken);

        var binding = GraphBinding.Create(context, typeof(CoordinateGraph));
        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Node);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var platform = MySqlGraphNodeIndexReadPlatform.Instance;
        await using var session = await platform.OpenSessionAsync(binding, execution, cancellationToken);
        await session.RequireReadViewAsync([source.Metadata], cancellationToken);
        var coordinates = source.Key!.Components;
        var literal = await session.QualifyWorkspaceCoordinateAsync(
            binding.Descriptor,
            coordinates[0],
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () => await session.QualifyWorkspaceCoordinateAsync(
            binding.Descriptor,
            coordinates[1],
            cancellationToken));

        // Assert
        Assert.Equal(expectedDomain, $"{literal.CharacterSet?.Value}/{literal.Collation}");
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);
    }

    private static void ConfigureNativeCoordinates(
        ModelBuilder model,
        bool fixedWidth,
        bool filtered = false
    )
    {
        ConfigureCoordinateRows(model, fixedWidth);
        ConfigureCoordinateEdges(model);

        var key = GraphKey.Components(
            (CoordinateKey value) => new
            {
                value.Kind,
                value.Id,
            },
            parts => new CoordinateKey(parts.Kind, parts.Id));

        model.HasGraph<CoordinateGraph>(graph =>
        {
            graph
                .IsDirected()
                .FixedInstance(7L);

            graph.Nodes<CoordinateRow>(source => source
                .HasNodeKey(
                    key,
                    row => new
                    {
                        Kind = "node",
                        row.Id,
                    })
                .HasOrderedIndex<byte[]>(
                    "bits",
                    index => index
                        .UseStorage(GraphNodeIndexStorage.Database)
                        .WithVisibility(GraphNodeIndexVisibility.Fixed)
                        .Key(row => row.Bits))
                .HasOrderedIndex<decimal>(
                    "amount",
                    index => index
                        .UseStorage(GraphNodeIndexStorage.Database)
                        .WithVisibility(GraphNodeIndexVisibility.Fixed)
                        .Key(row => row.Amount))
                .HasOrderedIndex<DateTime>(
                    "clock",
                    index => index
                        .UseStorage(GraphNodeIndexStorage.Database)
                        .WithVisibility(GraphNodeIndexVisibility.Fixed)
                        .Key(row => row.Recorded)));

            graph.Edges<CoordinateEdge>(source =>
            {
                source
                    .HasSource(
                        key,
                        row => new
                        {
                            Kind = "node",
                            Id = row.Origin,
                        })
                    .HasTarget(
                        key,
                        row => new
                        {
                            Kind = "node",
                            Id = row.Destination,
                        });

                if (filtered)
                {
                    // WHY: A filtered source has no generated endpoint FK preventing independent collation drift.
                    source.WhereSource(row => row.Id > 0);
                }
            });
        });
    }

    private static void ConfigureCoordinateRows(
        ModelBuilder model,
        bool fixedWidth
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        var node = model
            .Entity<CoordinateRow>()
            .ToTable("CoordinateRows")
            .UseStorageEngine("InnoDB");

        node.HasKey(row => row.Id);
        node
            .Property(row => row.Id)
            .HasColumnType("varchar(16)");

        node
            .Property(row => row.Bits)
            .HasColumnType(
                fixedWidth
                    ? "binary(2)"
                    : "varbinary(2)");

        node
            .Property(row => row.Amount)
            .HasPrecision(12, 6);

        node
            .Property(row => row.Recorded)
            .HasColumnType("datetime(6)")
            .HasPrecision(6);
    }

    private static void ConfigureCoordinateEdges(
        ModelBuilder model
    )
    {
        var edge = model
            .Entity<CoordinateEdge>()
            .ToTable("CoordinateEdges")
            .UseStorageEngine("InnoDB");

        edge.HasKey(row => row.Id);
        edge
            .Property(row => row.Origin)
            .HasColumnType("varchar(16)");

        edge
            .Property(row => row.Destination)
            .HasColumnType("varchar(16)");
    }

    /// <summary>Pairs a virtual origin with a native text identity.</summary>
    private readonly record struct CoordinateKey(
        string Kind,
        string Id
    );

    /// <summary>Provides independently ordered scalar coordinates.</summary>
    private sealed class CoordinateGraph : GraphAccess<long, CoordinateKey>;

    /// <summary>Stores exact numeric, temporal and binary values for native index reads.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class CoordinateRow : INativeHostEntity
    {
        /// <summary>Gets or sets the mapped part of the node key.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Gets or sets the exact two-byte sort value.</summary>
        public byte[] Bits { get; set; } = [];

        /// <summary>Gets or sets the six-place decimal sort value.</summary>
        public decimal Amount { get; set; }

        /// <summary>Gets or sets the clock value at microsecond precision.</summary>
        public DateTime Recorded { get; set; }
    }

    /// <summary>Repeats the text coordinate in two independent physical columns.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class CoordinateEdge : INativeHostEntity
    {
        /// <summary>Gets or sets the edge locator.</summary>
        public int Id { get; set; }

        /// <summary>Gets or sets the source text coordinate.</summary>
        public string Origin { get; set; } = string.Empty;

        /// <summary>Gets or sets the destination text coordinate.</summary>
        public string Destination { get; set; } = string.Empty;
    }
}
