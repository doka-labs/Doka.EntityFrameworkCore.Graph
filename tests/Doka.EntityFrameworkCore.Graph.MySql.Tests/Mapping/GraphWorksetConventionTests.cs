namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks host-wide converters against private native workspace semantics.</summary>
public sealed class GraphWorksetConventionTests
{
    private static readonly Guid s_hostToken = new("00112233-4455-6677-8899-aabbccddeeff");
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses the assembly's independently owned native databases.</summary>
    public GraphWorksetConventionTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task SingleAsync_HostConverters_RoundTripWhilePrivateOperationalPropertiesKeepNativeTypes(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            static _ => { },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await SeedAsync(context, cancellationToken);

        // Act
        var stored = await context
            .Set<ConventionNode>()
            .AsNoTracking()
            .SingleAsync(row => row.Id == 12, cancellationToken);

        var descriptor = GraphModelMapping.Get(context.Model, typeof(ConventionGraph));
        var host = context.Model.FindEntityType(typeof(ConventionNode))!;
        var node = context.Model.FindEntityType(descriptor.Workset.NodeEntityName)!;
        var header = context.Model.FindEntityType(descriptor.Workset.HeaderEntityName)!;

        // Assert
        Assert.Equal(7, stored.GraphId);
        Assert.Equal(12, stored.Id);
        Assert.True(stored.Enabled);
        Assert.Equal(s_hostToken, stored.HostToken);
        Assert.Equal(typeof(string), ProviderType(host.FindProperty(nameof(ConventionNode.GraphId))!));
        Assert.Equal(typeof(string), ProviderType(host.FindProperty(nameof(ConventionNode.Id))!));
        Assert.Equal(typeof(string), ProviderType(host.FindProperty(nameof(ConventionNode.Enabled))!));
        Assert.Equal(typeof(string), ProviderType(host.FindProperty(nameof(ConventionNode.HostToken))!));
        Assert.Equal(typeof(string), ProviderType(node.FindProperty("G0")!));
        Assert.Equal(typeof(string), ProviderType(node.FindProperty("K0")!));
        Assert.Equal(
            "7",
            node.FindProperty("G0")!.GetTypeMapping()
                .Converter!.ConvertToProvider(7L));

        Assert.Equal(
            "12",
            node.FindProperty("K0")!.GetTypeMapping()
                .Converter!.ConvertToProvider(12L));

        Assert.Equal(typeof(long), ProviderType(node.FindProperty("Sequence")!));
        Assert.Equal(typeof(Guid), ProviderType(node.FindProperty("OperationId")!));
        Assert.All(header.GetProperties(), property => Assert.Equal(typeof(bool), ProviderType(property)));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CanReachAsync_NativeRecursiveHeader_DecodesAnswersIndependentlyOfHostBooleanConverter(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            static _ => { },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await SeedAsync(context, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<ConventionGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var reachable = await graph.CanReachAsync(1, 12, cancellationToken);
        var unreachable = await graph.CanReachAsync(12, 1, cancellationToken);

        // Assert
        Assert.True(reachable);
        Assert.False(unreachable);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "WITH RECURSIVE",
                StringComparison.OrdinalIgnoreCase));

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadFrontierAsync_TemporaryFrontier_KeepsNumericSequenceOrderAcrossNineToTenAndReachesEof(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            static _ => { },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await SeedAsync(context, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var frontier = await ReadFrontierAsync(context, cancellationToken);

        // Assert
        Assert.Equal(new long[] { 1 }, frontier.Seed);
        Assert.True(frontier.SeedExhausted);
        Assert.Equal(11, frontier.Added);
        Assert.True(frontier.Advanced);
        Assert.Equal(
            new long[]
            {
                2,
                3,
                4,
                5,
                6,
                7,
                8,
                9,
                10,
                11,
                12,
            },
            frontier.Nodes);

        Assert.Equal(
            new (long, long)[]
            {
                (2, 3),
                (4, 5),
                (6, 7),
                (8, 9),
                (10, 11),
                (12, 12),
            },
            frontier.Sequences);

        Assert.True(frontier.Exhausted);
        Assert.Equal(0, frontier.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Runs the same bounded native frontier against an ordinary or supplied compiled model.</summary>
    internal static async Task<FrontierObservation> ReadFrontierAsync(
        ConventionContext context,
        CancellationToken cancellationToken
    )
    {
        var binding = context
            .Graph<ConventionGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        await using var workset = await MySqlGraphTemporaryWorkset<long>.CreateAsync(
            session,
            7L,
            cancellationToken);

        var next = new long[]
        {
            2,
            3,
            4,
            5,
            6,
            7,
            8,
            9,
            10,
            11,
            12,
        };

        var actual = new List<long>();
        var sequences = new List<(long First, long Last)>();
        long[] seed;
        var exhausted = false;

        await workset.SeedAsync(1, cancellationToken);
        using (var portion = await workset.ReadCurrentAsync(2, cancellationToken))
        {
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            seed = portion!.Nodes.ToArray();
        }

        using var seedEnd = await workset.ReadCurrentAsync(2, cancellationToken);
        var added = await workset.AddNextBatchAsync(next, cancellationToken);
        var advanced = await workset.AdvanceAsync(cancellationToken);

        // WHY: The fixed page bound also makes an incorrect continuation terminate as a failed assertion.
        for (var page = 0; page < 12; page++)
        {
            using var portion = await workset.ReadCurrentAsync(2, cancellationToken);

            if (portion is null)
            {
                exhausted = true;

                break;
            }

            actual.AddRange(portion.Nodes);
            sequences.Add((portion.FirstSequence, portion.LastSequence));
        }

        // WHY: Dispose the workset before constructing the observation so its RetainedRecords value represents
        // completed cleanup.
        // ReSharper disable once DisposeOnUsingVariable
        await workset.DisposeAsync();

        return new FrontierObservation(
            seed,
            seedEnd is null,
            added,
            advanced,
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            actual.ToArray(),
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            sequences.ToArray(),
            exhausted,
            execution.RetainedRecords);
    }

    internal static ConventionContext CreateContext(
        NativeDatabase database,
        IModel? model = null
    )
    {
        var builder = new DbContextOptionsBuilder<ConventionContext>();
        database.ConfigureOptions(builder, pooling: false, reset: true);

        if (model is not null)
        {
            builder.UseModel(model);
        }

        // WHY: This distinct context type gets its own normal EF model cache entry and no fixture-owned lifetime.
        return new ConventionContext(builder.Options);
    }

    private static Type ProviderType(
        IProperty property
    ) => property.GetTypeMapping()
            .Converter?.ProviderClrType
        ?? property.ClrType;

    internal static async Task SeedAsync(
        ConventionContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.EnsureCreatedAsync(cancellationToken);
        context.Add(
            new ConventionInstance
            {
                StorageId = 1,
                GraphId = 7,
            });

        for (var value = 1; value <= 12; value++)
        {
            context.Add(
                new ConventionNode
                {
                    StorageId = value,
                    GraphId = 7,
                    Id = value,
                    Enabled = true,
                    HostToken = s_hostToken,
                });

            if (value < 12)
            {
                context.Add(
                    new ConventionEdge
                    {
                        StorageId = value,
                        GraphId = 7,
                        FromId = value,
                        ToId = value + 1,
                    });
            }
        }

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
    }

    /// <summary>Captures native frontier results without deriving the tests' literal expected ordering.</summary>
    internal sealed record FrontierObservation(
        long[] Seed,
        bool SeedExhausted,
        long Added,
        bool Advanced,
        long[] Nodes,
        (long First, long Last)[] Sequences,
        bool Exhausted,
        long? RetainedRecords
    );

    /// <summary>Applies ordinary EF pre-conventions before declaring the independent host graph.</summary>
    public sealed class ConventionContext : DbContext
    {
        /// <summary>Uses the uniquely owned test database's native provider configuration.</summary>
        public ConventionContext(
            DbContextOptions<ConventionContext> options
        ) : base(options) { }

        /// <inheritdoc />
        protected override void ConfigureConventions(
            ModelConfigurationBuilder configurationBuilder
        )
        {
            configurationBuilder
                .Properties<long>()
                .HaveConversion<HostLongConverter>()
                .HaveMaxLength(32);

            configurationBuilder
                .Properties<bool>()
                .HaveConversion<HostBooleanConverter>()
                .HaveMaxLength(3);

            configurationBuilder
                .Properties<Guid>()
                .HaveConversion<HostGuidConverter>()
                .HaveMaxLength(40);
        }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            var instance = modelBuilder.Entity<ConventionInstance>();
            instance
                .ToTable("ConventionGraphs")
                .UseStorageEngine("InnoDB");

            instance.HasKey(row => row.StorageId);
            instance
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            instance
                .Property(row => row.GraphId)
                .ValueGeneratedNever();

            var node = modelBuilder.Entity<ConventionNode>();
            node
                .ToTable("ConventionNodes")
                .UseStorageEngine("InnoDB");

            node.HasKey(row => row.StorageId);
            node
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            node
                .Property(row => row.Id)
                .ValueGeneratedNever();

            var edge = modelBuilder.Entity<ConventionEdge>();
            edge
                .ToTable("ConventionEdges")
                .UseStorageEngine("InnoDB");

            edge.HasKey(row => row.StorageId);
            edge
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            modelBuilder.HasGraph<ConventionGraph>(graph =>
            {
                graph
                    .HasIdentity("native.host-conventions")
                    .IsDirected()
                    .AllowSelfEdges();

                graph.Instances<ConventionInstance>(source => source.HasGraphKey(row => row.GraphId));
                graph.Nodes<ConventionNode>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasNodeKey(row => row.Id));

                graph.Edges<ConventionEdge>(source => source
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId));
            });
        }
    }

    /// <summary>Provides scalar logical long identities through the ordinary typed graph entry point.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ConventionGraph : GraphAccess<long, long> { }

    /// <summary>A physical integer locator with a separately converted logical graph key.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ConventionInstance
    {
        /// <summary>Gets or sets the host's physical primary key.</summary>
        public int StorageId { get; set; }

        /// <summary>Gets or sets the converted logical graph identity.</summary>
        public long GraphId { get; set; }
    }

    /// <summary>A host node retaining all three globally configured conversion families.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ConventionNode
    {
        /// <summary>Gets or sets the host's physical primary key.</summary>
        public int StorageId { get; set; }

        /// <summary>Gets or sets the converted graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the converted canonical node identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets a host flag represented as YES or NO.</summary>
        public bool Enabled { get; set; }

        /// <summary>Gets or sets a host Guid represented with an explicit host prefix.</summary>
        public Guid HostToken { get; set; }
    }

    /// <summary>A host edge whose physical integer identity is independent of its converted endpoints.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ConventionEdge
    {
        /// <summary>Gets or sets the host's physical primary key.</summary>
        public int StorageId { get; set; }

        /// <summary>Gets or sets the converted graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the converted source identity.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the converted target identity.</summary>
        public long ToId { get; set; }
    }

    /// <summary>Makes lexicographic provider order observably different from numeric sequence order.</summary>
    public sealed class HostLongConverter : ValueConverter<long, string>
    {
        /// <summary>Converts host longs using an invariant, unpadded decimal representation.</summary>
        public HostLongConverter() : base(
            value => value.ToString(CultureInfo.InvariantCulture),
            value => long.Parse(value, CultureInfo.InvariantCulture)) { }
    }

    /// <summary>Makes raw SQL boolean values observably different from the host's storage contract.</summary>
    public sealed class HostBooleanConverter : ValueConverter<bool, string>
    {
        /// <summary>Converts host flags to explicit YES and NO strings.</summary>
        public HostBooleanConverter() : base(
            value => value
                ? "YES"
                : "NO",
            value => value == "YES") { }
    }

    /// <summary>Distinguishes host Guid storage from the workspace's operation identifier mapping.</summary>
    public sealed class HostGuidConverter : ValueConverter<Guid, string>
    {
        /// <summary>Converts host Guids through a bounded prefixed representation.</summary>
        public HostGuidConverter() : base(
            value => "host:" + value.ToString("N"),
            value => Guid.ParseExact(value.Substring(5), "N")) { }
    }
}
