namespace Doka.Graph.Providers.Tests;

/// <summary>Preserves native textual order even when the public mapped key is numeric.</summary>
public sealed class ProviderResultBasisConverterTests
{
    private readonly ProviderDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public ProviderResultBasisConverterTests(
        ProviderDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToArrayAsync_NumericClrKeyWithTextProviderOrder_KeepsExactForwardAndBackwardPositions(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        var commands = new OrderCommandProbe();
        await using var host = CreateProbedHost(database, commands);

        await host.Database.EnsureCreatedAsync(cancellationToken);
        AddConvertedNodes(host);
        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var query = host
            .Graph<ConvertedBasisGraph>()
            .InGraph(1L)
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    Algorithms =
                        new GraphAlgorithmOptions { ResultBasisStrategy = GraphResultBasisStrategy.Shared },
                })
            .Nodes
            .Select(node => node.Key);

        var reference = host
            .Graph<ConvertedBasisGraph>()
            .InGraph(1L)
            .Structural()
            .Nodes
            .Select(node => node.Key);

        int[] expected = database.Target.IsPostgres
            ? [2, 1, 3]
            : [1, 2, 3];

        // Act
        var native = await host
            .Database
            .SqlQueryRaw<long>("SELECT \"StorageId\" AS \"Value\" FROM \"ConvertedBasisNodes\" ORDER BY \"Code\"")
            .ToArrayAsync(cancellationToken);

        var ordinary = await host
            .Set<ConvertedBasisNode>()
            .AsNoTracking()
            .OrderBy(row => row.Code)
            .Select(row => row.Code)
            .ToArrayAsync(cancellationToken);

        var direct = await reference.ToPageAsync(new GraphPageRequest.Offset(0, 3, true), cancellationToken);
        var first = await query.ToPageAsync(
            new GraphPageRequest.Seek(null, SeekDirection.Forward, 1, true),
            cancellationToken);

        var second = await query.ToPageAsync(
            new GraphPageRequest.Seek(first.After, SeekDirection.Forward, 1),
            cancellationToken);

        var previous = await query.ToPageAsync(
            new GraphPageRequest.Seek(second.Before, SeekDirection.Backward, 1),
            cancellationToken);

        WriteNativeOrder(target, native, ordinary, direct.Items, first.Items, commands);

        // Assert
        Assert.Equal(expected.Select(value => (long)value), native);
        Assert.Equal(expected, ordinary);
        Assert.Equal(expected, direct.Items);
        Assert.Equal(expected[0], Assert.Single(first.Items));
        Assert.Equal(expected[1], Assert.Single(second.Items));
        Assert.Equal(first.Items, previous.Items);
        Assert.Equal(3L, first.TotalCount);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToArrayAsync_NonkeyNativeText_DefaultOrderPreservesSourceCollationAndSeekPositions(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<ConvertedBasisContext>(options => new ConvertedBasisContext(options));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        AddConvertedNodes(host);
        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
        await using var transaction = await host.Database.BeginTransactionAsync(
            database.Target.ReadIsolation,
            cancellationToken);

        var query = host
            .Graph<NonkeyBasisGraph>()
            .InGraph(1L)
            .Structural()
            .Nodes
            .Select(node => node.Key);

        // Act
        var ordinary = await host
            .Set<ConvertedBasisNode>()
            .AsNoTracking()
            .OrderBy(row => row.Code)
            .Select(row => row.StorageId)
            .ToArrayAsync(cancellationToken);

        var first = await query.ToPageAsync(new GraphPageRequest.Offset(0, 1, true), cancellationToken);
        var second = await query.ToPageAsync(
            new GraphPageRequest.Seek(first.After, SeekDirection.Forward, 1),
            cancellationToken);

        var previous = await query.ToPageAsync(
            new GraphPageRequest.Seek(second.Before, SeekDirection.Backward, 1),
            cancellationToken);

        // Assert
        Assert.Equal(ordinary[0], Assert.Single(first.Items));
        Assert.Equal(ordinary[1], Assert.Single(second.Items));
        Assert.Equal(first.Items, previous.Items);
        Assert.Equal(3L, first.TotalCount);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    private static ConvertedBasisContext CreateProbedHost(
        ProviderDatabase database,
        OrderCommandProbe commands
    ) => database.CreateContext<ConvertedBasisContext>(options => new ConvertedBasisContext(
        new DbContextOptionsBuilder<ConvertedBasisContext>(options).AddInterceptors(commands)
            .Options));

    /// <summary>Adds three nodes whose numeric codes map to the mixed-case texts a, B and c.</summary>
    private static void AddConvertedNodes(
        ConvertedBasisContext host
    ) => host.AddRange(
        new ConvertedBasisNode
        {
            StorageId = 1,
            Code = 1,
        },
        new ConvertedBasisNode
        {
            StorageId = 2,
            Code = 2,
        },
        new ConvertedBasisNode
        {
            StorageId = 3,
            Code = 3,
        });

    private void WriteNativeOrder(
        string target,
        long[] native,
        int[] ordinary,
        IReadOnlyList<int> direct,
        IReadOnlyList<int> shared,
        OrderCommandProbe commands
    ) => _output.WriteLine(
        "CONVERTED_BASIS_NATIVE_ORDER "
        + JsonSerializer.Serialize(
            new
            {
                Target = target,
                Native = native,
                Ordinary = ordinary,
                Direct = direct,
                Shared = shared,
                OrderedCommands = commands.Commands.Where(text => text.Contains("ORDER BY", StringComparison.Ordinal)),
            }));

    private sealed class OrderCommandProbe : DbCommandInterceptor
    {
        internal List<string> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData data,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            Commands.Add(command.CommandText);

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Owns a complete physical model independently of the default feature fixture.</summary>
    public sealed class ConvertedBasisContext : DbContext
    {
        public ConvertedBasisContext(
            DbContextOptions<ConvertedBasisContext> options
        ) : base(options) { }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            ConfigureRows(modelBuilder);
            ConfigureGraphs(modelBuilder);
        }

        private void ConfigureRows(
            ModelBuilder modelBuilder
        )
        {
            var sqlite = Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite";
            var postgres = Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL";
            var type = sqlite switch
            {
                true => "TEXT",
                _ when postgres => "text",
                _ => "nvarchar(64)",
            };

            var collation = sqlite switch
            {
                true => "NOCASE",
                _ when postgres => "C",
                _ => null,
            };

            // WHY: EF consumes both lambdas as expression trees; switch expressions cannot be represented there.
            var converter = new ValueConverter<int, string>(
                value => value == 1
                    ? "a"
                    : value == 2
                        ? "B"
                        : "c",
                value => string.Equals(value, "A", StringComparison.OrdinalIgnoreCase)
                    ? 1
                    : string.Equals(value, "B", StringComparison.OrdinalIgnoreCase)
                        ? 2
                        : 3);

            var nodes = modelBuilder.Entity<ConvertedBasisNode>();
            nodes
                .ToTable("ConvertedBasisNodes")
                .HasKey(row => row.StorageId);

            nodes
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            nodes
                .Property(row => row.Code)
                .HasConversion(converter)
                .HasColumnType(type)
                .HasMaxLength(64);

            var edges = modelBuilder.Entity<ConvertedBasisEdge>();
            edges
                .ToTable("ConvertedBasisEdges")
                .HasKey(row => row.Id);

            edges
                .Property(row => row.Id)
                .ValueGeneratedNever();

            edges
                .Property(row => row.Source)
                .HasConversion(converter)
                .HasColumnType(type)
                .HasMaxLength(64);

            edges
                .Property(row => row.Target)
                .HasConversion(converter)
                .HasColumnType(type)
                .HasMaxLength(64);

            if (collation is not null)
            {
                nodes
                    .Property(row => row.Code)
                    .UseCollation(collation);

                edges
                    .Property(row => row.Source)
                    .UseCollation(collation);

                edges
                    .Property(row => row.Target)
                    .UseCollation(collation);
            }
        }

        private static void ConfigureGraphs(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder.HasGraph<ConvertedBasisGraph>(graph =>
            {
                graph
                    .HasIdentity("set.converted.basis")
                    .FixedInstance(1L)
                    .IsDirected();

                graph.Nodes<ConvertedBasisNode>(node => node.HasNodeKey(row => row.Code));
                graph.Edges<ConvertedBasisEdge>(edge => edge
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target));
            });

            modelBuilder.HasGraph<NonkeyBasisGraph>(graph =>
            {
                graph
                    .HasIdentity("set.nonkey.basis")
                    .FixedInstance(1L)
                    .IsDirected();

                graph.Nodes<ConvertedBasisNode>(node => node
                    .HasNodeKey(row => row.StorageId)
                    .DefaultOrder(order => order.Ascending(row => row.Code)));
            });
        }
    }

    /// <summary>Uses a native text default order independently of its numeric graph key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NonkeyBasisGraph : GraphAccess<long, long>;

    /// <summary>Declares numeric public keys over native textual source coordinates.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ConvertedBasisGraph : GraphAccess<long, int>;

    /// <summary>Keeps a narrow physical locator separately from the converted logical key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ConvertedBasisNode
    {
        /// <summary>Gets or sets the physical original locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the numeric public key stored as native text.</summary>
        public int Code { get; set; }
    }

    /// <summary>Declares compatible endpoint conversion even when this fixture has no edges.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ConvertedBasisEdge
    {
        /// <summary>Gets or sets the physical edge locator.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source public key.</summary>
        public int Source { get; set; }

        /// <summary>Gets or sets the target public key.</summary>
        public int Target { get; set; }
    }
}
