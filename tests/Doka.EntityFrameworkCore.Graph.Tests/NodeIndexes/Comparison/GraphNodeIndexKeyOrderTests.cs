using System.Data.SqlTypes;

namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks compiled managed key orders against native SQL order and independent provider rules.</summary>
public sealed class GraphNodeIndexKeyOrderTests
{
    /// <summary>Retains a numeric enum order independently of declaration naming.</summary>
    public enum OrderCategory
    {
        /// <summary>Identifies the earlier numeric value.</summary>
        Earlier = -4,

        /// <summary>Identifies the later numeric value.</summary>
        Later = 7,
    }

    private const string Sqlite = "Microsoft.EntityFrameworkCore.Sqlite";

    /// <summary>Checks the supported primitive, binary, clock and GUID orders against actual SQLite ordering.</summary>
    [Fact]
    public async Task ScalarParity_NativeScalarRecipes_MatchSqlite()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        await using var context = Create(connection);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        context.AddRange(
            new OrderRow
            {
                Id = 1,
                Group = -7,
                Flag = true,
                Category = OrderCategory.Later,
                Blob = [1, 0],
                Instant = new DateTime(2024, 2, 1),
                Day = new DateOnly(2024, 2, 1),
                Clock = new TimeOnly(12, 1),
                CanonicalGuid = Guid.Parse("10000000-0000-0000-0000-000000000000"),
            },
            new OrderRow
            {
                Id = 2,
                Group = 2,
                Flag = false,
                Category = OrderCategory.Earlier,
                Blob = [1],
                Instant = new DateTime(2023, 12, 31),
                Day = new DateOnly(2023, 12, 31),
                Clock = new TimeOnly(2, 1),
                CanonicalGuid = Guid.Parse("00000000-0000-0000-0000-000000000001"),
            });

        await context.SaveChangesAsync(cancellationToken);

        // Act
        bool[] results =
        [
            await ScalarParity(context, nameof(OrderRow.Group), row => row.Group, cancellationToken),
            await ScalarParity(context, nameof(OrderRow.Flag), row => row.Flag, cancellationToken),
            await ScalarParity(context, nameof(OrderRow.Category), row => row.Category, cancellationToken),
            await ScalarParity(context, nameof(OrderRow.Blob), row => row.Blob, cancellationToken),
            await ScalarParity(context, nameof(OrderRow.Instant), row => row.Instant, cancellationToken),
            await ScalarParity(context, nameof(OrderRow.Day), row => row.Day, cancellationToken),
            await ScalarParity(context, nameof(OrderRow.Clock), row => row.Clock, cancellationToken),
            await ScalarParity(context, nameof(OrderRow.CanonicalGuid), row => row.CanonicalGuid, cancellationToken),
        ];

        // Assert
        Assert.All(results, Assert.True);
    }

    /// <summary>Keeps node tie order explicit and independent from a native case-insensitive text collation.</summary>
    [Fact]
    public void Create_CanonicalIdentityOrder_DoesNotClaimNativeTextOrder()
    {
        // Arrange
        using var connection = new SqliteConnection("Data Source=:memory:");
        using var context = Create(connection);
        var key = Key<string>(context, [nameof(OrderRow.Text)], [[]], "NOCASE");
        var custom = Key<SortCode>(context, [nameof(OrderRow.Code)], [[]]);

        // Act
        var native = GraphNodeIndexKeyOrder.Create<string>(key, false, GraphNodeIndexNullOrder.Unspecified, Sqlite);
        var identity = GraphNodeIndexKeyOrder.CreateIdentity<string>(key);
        var convertedIdentity = GraphNodeIndexKeyOrder.CreateIdentity<SortCode>(custom);

        // Assert
        Assert.Equal(0, native.Compare("a", "A"));
        Assert.Equal(Math.Sign(string.CompareOrdinal("a", "A")), identity.Compare("a", "A"));
        Assert.Equal(1, convertedIdentity.Compare(new SortCode(1), new SortCode(9)));
    }

    /// <summary>Checks that repeated typed comparisons allocate neither boxed leaves nor component buffers.</summary>
    [Fact]
    public void Compare_TypedCompoundComparisons_DoNotAllocateComponentBuffers()
    {
        // Arrange
        using var connection = new SqliteConnection("Data Source=:memory:");
        using var context = Create(connection);
        var key = Key<CompoundKey>(
            context,
            [nameof(OrderRow.Group), nameof(OrderRow.Rank), nameof(OrderRow.Code)],
            [[nameof(CompoundKey.Group)], [nameof(CompoundKey.Rank)], [nameof(CompoundKey.Code)]]);

        var comparer = GraphNodeIndexKeyOrder.Create<CompoundKey>(key, false, GraphNodeIndexNullOrder.First, Sqlite);
        var left = new CompoundKey(1, 2, new SortCode(1));
        var right = new CompoundKey(1, 2, new SortCode(9));

        // WHY: Initialize generic comparer statics and the compiled delegate before measuring per-call allocations.
        for (var iteration = 0; iteration < 128; iteration++)
        {
            _ = comparer.Compare(left, right);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        var checksum = 0;

        // Act
        for (var iteration = 0; iteration < 1024; iteration++)
        {
            checksum += comparer.Compare(left, right);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.Equal(1024, checksum);
        Assert.Equal(0, allocated);
    }

    /// <summary>Reuses a session-owned encoding proof and honors cancellation before probing.</summary>
    [Fact]
    public async Task ReadSqliteEncodingAsync_EncodingProof_IsSessionScopedAndCancellationAware()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<GraphNodeIndexSourceReaderTests.PopulationContext>()
            .UseSqlite(connection, provider => provider.UseGraphs())
            .Options;

        await using var context = new GraphNodeIndexSourceReaderTests.PopulationContext(options);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var binding = GraphBinding.Create(context, typeof(GraphNodeIndexSourceReaderTests.PopulationGraph));
        await using var session = await SqliteGraphReadPlatform.Instance
            .OpenSessionAsync(binding, execution, cancellationToken);

        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await GraphNodeIndexKeyOrder.ReadSqliteEncodingAsync(session, canceled.Token));

        var first = await GraphNodeIndexKeyOrder.ReadSqliteEncodingAsync(session, cancellationToken);
        var second = await GraphNodeIndexKeyOrder.ReadSqliteEncodingAsync(session, cancellationToken);
        var instances = await context
            .Set<GraphNodeIndexSourceReaderTests.PopulationScope>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal("UTF-8", first);
        Assert.Same(first, second);
        Assert.Equal(2, instances);
    }

    /// <summary>Uses SQL Server's framework scalar oracles rather than CLR Guid or ordinary BLOB order.</summary>
    [Fact]
    public void Create_SqlServerRecipes_MatchSqlTypes()
    {
        // Arrange
        using var connection = new SqliteConnection("Data Source=:memory:");
        using var context = Create(connection);
        var guidKey = Key<Guid>(context, [nameof(OrderRow.SqlGuid)], [[]]);
        var binaryKey = Key<byte[]>(context, [nameof(OrderRow.SqlBinary)], [[]]);
        const string? provider = "Microsoft.EntityFrameworkCore.SqlServer";
        Guid[] guids =
        [
            Guid.Parse("10000000-0000-0000-0000-000000000000"),
            Guid.Parse("00000000-0000-0000-0000-000000000001"),
        ];

        byte[] firstBinary = [1];
        byte[] secondBinary = [1, 0, 0];

        // Act
        var guidOrder = GraphNodeIndexKeyOrder.Create<Guid>(
            guidKey,
            false,
            GraphNodeIndexNullOrder.Unspecified,
            provider);

        var binaryOrder = GraphNodeIndexKeyOrder.Create<byte[]>(
            binaryKey,
            false,
            GraphNodeIndexNullOrder.Unspecified,
            provider);

        var guidComparison = guidOrder.Compare(guids[0], guids[1]);
        var binaryComparison = binaryOrder.Compare(firstBinary, secondBinary);

        // Assert
        Assert.Equal(
            Math.Sign(
                new SqlGuid(guids[0])
                    .CompareTo(new SqlGuid(guids[1]))),
            Math.Sign(guidComparison));

        Assert.NotEqual(
            Math.Sign(
                guids[0]
                    .CompareTo(guids[1])),
            Math.Sign(guidComparison));

        Assert.Equal(
            new SqlBinary(firstBinary)
                .CompareTo(new SqlBinary(secondBinary)),
            binaryComparison);

        Assert.Equal(0, binaryComparison);
    }

    /// <summary>Places PostgreSQL floating NaN above infinity in both comparison directions.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Create_PostgreSqlNaN_UsesNativeHighOrder(
        bool descending
    )
    {
        // Arrange
        using var connection = new SqliteConnection("Data Source=:memory:");
        using var context = Create(connection);
        var key = Key<double>(context, [nameof(OrderRow.FloatingValue)], [[]]);

        // Act
        var comparer = GraphNodeIndexKeyOrder.Create<double>(
            key,
            descending,
            GraphNodeIndexNullOrder.Unspecified,
            "Npgsql.EntityFrameworkCore.PostgreSQL");

        var comparison = comparer.Compare(double.NaN, double.PositiveInfinity);

        // Assert
        Assert.Equal(
            descending
                ? -1
                : 1,
            comparison);

        Assert.Equal(0, comparer.Compare(double.NaN, double.NaN));
        Assert.Equal(0, comparer.Compare(-0d, 0d));
    }

    /// <summary>Preserves compound ordering, explicit null placement and converter-selected provider values.</summary>
    [Theory]
    [InlineData(false, GraphNodeIndexNullOrder.First)]
    [InlineData(false, GraphNodeIndexNullOrder.Last)]
    [InlineData(true, GraphNodeIndexNullOrder.First)]
    [InlineData(true, GraphNodeIndexNullOrder.Last)]
    public async Task ToArrayAsync_CompoundConvertedOrder_MatchesSqlite(
        bool descending,
        GraphNodeIndexNullOrder nullOrder
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        await using var context = Create(connection);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        OrderRow[] rows =
        [
            new()
            {
                Id = 1,
                Group = 1,
                Rank = null,
                Code = new SortCode(1),
            },
            new()
            {
                Id = 2,
                Group = 1,
                Rank = 1,
                Code = new SortCode(1),
            },
            new()
            {
                Id = 3,
                Group = 1,
                Rank = 1,
                Code = new SortCode(9),
            },
            new()
            {
                Id = 4,
                Group = 0,
                Rank = 2,
                Code = new SortCode(2),
            },
            new()
            {
                Id = 5,
                Group = 0,
                Rank = null,
                Code = new SortCode(7),
            },
        ];

        // WHY: The callee only reads this params array; nothing is stored into it.
        // ReSharper disable once CoVariantArrayConversion
        context.AddRange(rows);
        await context.SaveChangesAsync(cancellationToken);
        var descriptor = Key<CompoundKey>(
            context,
            [nameof(OrderRow.Group), nameof(OrderRow.Rank), nameof(OrderRow.Code)],
            [[nameof(CompoundKey.Group)], [nameof(CompoundKey.Rank)], [nameof(CompoundKey.Code)]]);

        var comparer = GraphNodeIndexKeyOrder.Create<CompoundKey>(descriptor, descending, nullOrder, Sqlite);
        var nullFirst = nullOrder is GraphNodeIndexNullOrder.First;
        var query = descending
            ? context
                .Rows
                .OrderByDescending(row => row.Group)
                .ThenBy(row => row.Rank == null != nullFirst)
                .ThenByDescending(row => row.Rank)
                .ThenByDescending(row => row.Code)
            : context
                .Rows
                .OrderBy(row => row.Group)
                .ThenBy(row => row.Rank == null != nullFirst)
                .ThenBy(row => row.Rank)
                .ThenBy(row => row.Code);

        // Act
        var expected = await query
            .Select(row => row.Id)
            .ToArrayAsync(cancellationToken);

        Array.Sort(
            rows,
            (left, right) => comparer.Compare(
                new CompoundKey(left.Group, left.Rank, left.Code),
                new CompoundKey(right.Group, right.Rank, right.Code)));

        // Assert
        Assert.Equal(expected, rows.Select(row => row.Id));
        Assert.Equal(
            GraphSupportStatus.Supported,
            GraphNodeIndexKeyOrder.Inspect(descriptor, nullOrder, Sqlite)
                .Status);
    }

    /// <summary>Qualifies SQLite's three encoded BINARY orders and its UTF-8 built-in text collations.</summary>
    [Theory]
    [InlineData("BINARY", "UTF-8")]
    [InlineData("BINARY", "UTF-16le")]
    [InlineData("BINARY", "UTF-16be")]
    [InlineData("NOCASE", "UTF-8")]
    [InlineData("RTRIM", "UTF-8")]
    public async Task ToArrayAsync_TextOrder_MatchesActualDatabaseEncoding(
        string collation,
        string encoding
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = $"PRAGMA encoding = '{encoding}'";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var context = Create(connection);
        await context.Database.EnsureCreatedAsync(cancellationToken);
        string[] values = ["a", "A", "a ", "a  ", "b", "\u0100", "\u00ff", "\U00010000", "\ue000", "\0a", "\0b"];

        // WHY: Preserve input ordinals so native-equal collation aliases can be compared with a unique tie-breaker.
        for (var index = 0; index < values.Length; index++)
        {
            context.Add(
                new OrderRow
                {
                    Id = index + 1,
                    Text = values[index],
                });
        }

        await context.SaveChangesAsync(cancellationToken);
        var descriptor = Key<string>(context, [nameof(OrderRow.Text)], [[]], collation);
        var comparer = GraphNodeIndexKeyOrder.Create<string>(
            descriptor,
            false,
            GraphNodeIndexNullOrder.Unspecified,
            Sqlite,
            encoding);

        // Act
        var native = await context
            .Rows
            .OrderBy(row => EF.Functions.Collate(row.Text, collation))
            .ThenBy(row => row.Id)
            .Select(row => row.Id)
            .ToArrayAsync(cancellationToken);

        var managed = Enumerable
            .Range(0, values.Length)
            .ToArray();

        Array.Sort(
            managed,
            (left, right) =>
            {
                var comparison = comparer.Compare(values[left], values[right]);

                return comparison is 0
                    ? left.CompareTo(right)
                    : comparison;
            });

        // Assert
        Assert.Equal(native, managed.Select(index => (long)index + 1));
    }

    /// <summary>Rejects unknown collations and leaves SQLite BINARY conditional until its encoding is proved.</summary>
    [Fact]
    public void Inspect_UnknownTextOrder_NeverUsesClrDefault()
    {
        // Arrange
        using var connection = new SqliteConnection("Data Source=:memory:");
        using var context = Create(connection);
        var unknown = Key<string>(context, [nameof(OrderRow.Text)], [[]], "host_custom");
        var binary = Key<string>(context, [nameof(OrderRow.Text)], [[]], "BINARY");

        // Act
        var unknownSupport = GraphNodeIndexKeyOrder.Inspect(unknown, GraphNodeIndexNullOrder.First, Sqlite);
        var binarySupport = GraphNodeIndexKeyOrder.Inspect(binary, GraphNodeIndexNullOrder.First, Sqlite);
        var failure = Record.Exception(() => GraphNodeIndexKeyOrder.Create<string>(
            unknown,
            false,
            GraphNodeIndexNullOrder.First,
            Sqlite));

        // Assert
        Assert.Equal(GraphSupportStatus.Unsupported, unknownSupport.Status);
        Assert.Equal(
            "NodeIndexNativeTextOrderUnsupported",
            Assert.Single(unknownSupport.Requirements)
                .Code);

        Assert.Equal(GraphSupportStatus.Conditional, binarySupport.Status);
        Assert.Equal(
            "NodeIndexTextEncodingRequired",
            Assert.Single(binarySupport.Requirements)
                .Code);

        Assert.IsType<GraphQueryException>(failure);
    }

    private static OrderContext Create(
        SqliteConnection connection
    ) => new(
        new DbContextOptionsBuilder<OrderContext>().UseSqlite(connection)
            .Options);

    private static async Task<bool> ScalarParity<T>(
        OrderContext context,
        string property,
        Expression<Func<OrderRow, T>> projection,
        CancellationToken cancellationToken
    )
    {
        var key = Key<T>(context, [property], [[]]);
        var comparer = GraphNodeIndexKeyOrder.Create<T>(key, false, GraphNodeIndexNullOrder.Unspecified, Sqlite);
        var query = context.Rows.Select(projection);
        var native = await query
            .OrderBy(value => value)
            .ToArrayAsync(cancellationToken);

        var managed = await query.ToArrayAsync(cancellationToken);
        Array.Sort(managed, comparer);

        return native.Length == managed.Length
            && native
                .Zip(managed)
                .All(pair => comparer.Compare(pair.First, pair.Second) is 0);
    }

    private static GraphKeyDescriptor Key<TKey>(
        OrderContext context,
        string[] names,
        string[][] paths,
        string? collation = null
    )
    {
        var entity = context.Model.FindEntityType(typeof(OrderRow))!;
        var properties = names
            .Select(name =>
            {
                var property = entity.FindProperty(name)!;
                var mapping = property.GetRelationalTypeMapping();
                var facts = new GraphNativePropertyFacts(
                    entity.Name,
                    name,
                    "Rows",
                    null,
                    name,
                    mapping.StoreType,
                    collation,
                    mapping.Converter?.ProviderClrType ?? property.ClrType,
                    property.IsNullable,
                    null,
                    null,
                    null,
                    null);

                return new GraphPropertyDescriptor(property, [facts]);
            })
            .ToArray();

        return new GraphKeyDescriptor(typeof(TKey), properties, null, null, null, canonicalPaths: paths);
    }

    /// <summary>Identifies one converted model scalar without implying its provider order.</summary>
    public readonly record struct SortCode(long Value);

    /// <summary>Retains the exact ordered canonical components.</summary>

    // WHY: Graph's key comparer reads these members through the declared component paths.
    // ReSharper disable NotAccessedPositionalProperty.Global
    public readonly record struct CompoundKey(
        int Group,
        int? Rank,
        SortCode Code
    );

    // ReSharper restore NotAccessedPositionalProperty.Global

    /// <summary>Provides actual mapped scalar storage for native order probes.</summary>
    public sealed class OrderContext : DbContext
    {
        /// <summary>Uses the caller-owned native SQLite connection.</summary>
        public OrderContext(
            DbContextOptions<OrderContext> options
        ) : base(options) { }

        /// <summary>Gets the native ordering population.</summary>
        public DbSet<OrderRow> Rows => Set<OrderRow>();

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<OrderRow>()
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<OrderRow>()
                .Property(row => row.Code)
                .HasConversion(value => -value.Value, value => new SortCode(-value));

            modelBuilder
                .Entity<OrderRow>()
                .Property(row => row.SqlGuid)
                .HasColumnType("uniqueidentifier");

            modelBuilder
                .Entity<OrderRow>()
                .Property(row => row.SqlBinary)
                .HasColumnType("varbinary");

            modelBuilder
                .Entity<OrderRow>()
                .Property(row => row.FloatingValue)
                .HasColumnType("double precision");
        }
    }

    /// <summary>Contains nullable, converted and text components for native parity checks.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OrderRow
    {
        /// <summary>Gets or sets the unique fixture locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the first compound coordinate.</summary>
        public int Group { get; set; }

        /// <summary>Gets or sets the explicitly nullable coordinate.</summary>
        public int? Rank { get; set; }

        /// <summary>Gets or sets a model scalar whose native order is reversed by conversion.</summary>
        public SortCode Code { get; set; }

        /// <summary>Gets or sets a native text value.</summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>Gets or sets a uniqueidentifier-shaped metadata value for independent SQL Server proof.</summary>
        public Guid SqlGuid { get; set; }

        /// <summary>Gets or sets a varbinary-shaped metadata value for independent SQL Server proof.</summary>
        public byte[] SqlBinary { get; set; } = [];

        /// <summary>Gets or sets a PostgreSQL floating-point-shaped metadata value for NaN order proof.</summary>
        public double FloatingValue { get; set; }

        /// <summary>Gets or sets a native boolean scalar.</summary>
        public bool Flag { get; set; }

        /// <summary>Gets or sets an enum with numeric native storage.</summary>
        public OrderCategory Category { get; set; }

        /// <summary>Gets or sets an ordinary native BLOB.</summary>
        public byte[] Blob { get; set; } = [];

        /// <summary>Gets or sets an ordered date and clock value.</summary>
        public DateTime Instant { get; set; }

        /// <summary>Gets or sets an ordered date value.</summary>
        public DateOnly Day { get; set; }

        /// <summary>Gets or sets an ordered clock value.</summary>
        public TimeOnly Clock { get; set; }

        /// <summary>Gets or sets a canonical ASCII GUID representation.</summary>
        public Guid CanonicalGuid { get; set; }
    }
}
