namespace Doka.Graph.Providers.Tests;

/// <summary>Qualifies PostgreSQL timezone-free transport for Graph instants and ordinary Host fields.</summary>
public sealed class ProviderTimestampContractTests
{
    private static readonly DateTime s_epoch = new(
        2026,
        1,
        1,
        0,
        0,
        0,
        DateTimeKind.Utc);

    private static readonly GraphTimePolicy s_inputPolicy = new(
        GraphTimePrecision.Microseconds,
        inputConverter: InterpretInput);

    private readonly ProviderDatabaseFixture _fixture;

    public ProviderTimestampContractTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets the selected PostgreSQL engines, Host codec forms and explicit input kinds.</summary>
    public static TheoryData<string, bool, bool> TimestampCases
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            foreach (var target in ProviderTarget
                .Selected()
                .Where(target => target.IsPostgres))
            {
                foreach (var hostConverter in new[] { false, true })
                {
                    foreach (var unspecified in new[] { false, true })
                    {
                        cases.Add(target.Alias, hostConverter, unspecified);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Round-trips UTC instants without changing Host converters or unrelated timestamp fields.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(TimestampCases))]
    public async Task ReplaceAsync_TimestampWithoutTimeZone_PreservesGraphUtcAndExistingHostContracts(
        string target,
        bool hostConverter,
        bool unspecified
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var timestamp = hostConverter
            ? await ArrangeAsync<NormalUtcCodec>(resources, target, unspecified, cancellationToken)
            : await ArrangeAsync<NoCodec>(resources, target, unspecified, cancellationToken);

        // Act
        // WHY: A window set is already canonical when passed to Graph; interpret raw input at
        // its creation boundary with the same policy rather than the local-machine default.
        var receipt = await timestamp
            .Scope
            .Mutations()
            .Edge(10)
            .Availability
            .ReplaceAsync(
                GraphWindowSet.Create([new GraphTimeWindow(timestamp.Start, timestamp.End)], s_inputPolicy),
                cancellationToken);

        var observed = await ObserveAsync(timestamp, cancellationToken);

        // Assert
        AssertTimestamps(timestamp, hostConverter, receipt, observed);
    }

    private async Task<TimestampCase> ArrangeAsync<TCodec>(
        GraphTestResources resources,
        string target,
        bool unspecified,
        CancellationToken cancellationToken
    )
    {
        var database = resources.Own(
            await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false));

        var host = resources.Own(
            database.CreateContext<TimestampContext<TCodec>>(options => new TimestampContext<TCodec>(options)));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        var transaction = resources.Own(
            await host.Database.BeginTransactionAsync(
                ProviderTarget.MutationIsolation,
                cancellationToken));

        var expected = s_epoch.AddTicks(1_234_560);
        var hostClock = DateTime.SpecifyKind(s_epoch.AddDays(2), DateTimeKind.Unspecified);
        host.AddRange(
            new TimestampNode { Id = 1 },
            new TimestampNode { Id = 2 },
            new TimestampEdge
            {
                Id = 10,
                Source = 1,
                Target = 2,
                HostClock = hostClock,
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var start = unspecified
            ? DateTime.SpecifyKind(expected.AddHours(2), DateTimeKind.Unspecified)
            : expected;

        var end = unspecified
            ? DateTime.SpecifyKind(expected.AddHours(3), DateTimeKind.Unspecified)
            : expected.AddHours(1);

        var scope = host
            .Graph<TimestampGraph>()
            .InGraph(1L)
            .Structural();

        return new TimestampCase(
            host,
            transaction,
            scope,
            expected,
            hostClock,
            start,
            end);
    }

    /// <summary>Reads the stored window back through EF, Graph instants and the native oracle.</summary>
    private static async Task<TimestampObservation> ObserveAsync(
        TimestampCase timestamp,
        CancellationToken cancellationToken
    )
    {
        var stored = await timestamp
            .Host
            .Set<TimestampEdge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken: cancellationToken);

        var included = await timestamp
            .Scope
            .AsOf(timestamp.Expected)
            .Edges
            .LongCountAsync(cancellationToken);

        var rawIncluded = await timestamp
            .Scope
            .AsOf(DateTime.SpecifyKind(timestamp.Expected.AddHours(2), DateTimeKind.Unspecified))
            .Edges
            .LongCountAsync(cancellationToken);

        var excluded = await timestamp
            .Scope
            .AsOf(timestamp.Expected.AddHours(1))
            .Edges
            .LongCountAsync(cancellationToken);

        var oracle = await ReadNativeAsync(timestamp.Host, cancellationToken);
        var model = timestamp
            .Host
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(TimestampEdge))!;

        var declared = model.FindProperty(nameof(TimestampEdge.StartUtc))!.GetValueConverter();

        return new TimestampObservation(
            stored,
            included,
            rawIncluded,
            excluded,
            oracle,
            model,
            declared);
    }

    private static void AssertTimestamps(
        TimestampCase timestamp,
        bool hostConverter,
        GraphChangeReceipt receipt,
        TimestampObservation observed
    )
    {
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.Equal(timestamp.Expected.Ticks, observed.Stored.StartUtc!.Value.Ticks);
        Assert.Equal(
            timestamp.Expected.AddHours(1)
                .Ticks,
            observed.Stored.EndUtc!.Value.Ticks);

        Assert.Equal(DateTimeKind.Utc, observed.Stored.StartUtc.Value.Kind);
        Assert.Equal(DateTimeKind.Utc, observed.Stored.EndUtc.Value.Kind);
        Assert.Equal(1L, observed.Included);
        Assert.Equal(1L, observed.RawIncluded);
        Assert.Equal(0L, observed.Excluded);
        Assert.Equal(timestamp.Expected.Ticks, observed.Oracle.Start.Ticks);
        Assert.Equal(
            timestamp.Expected.AddHours(1)
                .Ticks,
            observed.Oracle.End.Ticks);

        Assert.Equal(DateTimeKind.Unspecified, observed.Oracle.Start.Kind);
        Assert.Equal(timestamp.HostClock.Ticks, observed.Oracle.Host.Ticks);
        Assert.Equal(timestamp.HostClock.Ticks, observed.Stored.HostClock.Ticks);
        Assert.Equal(DateTimeKind.Unspecified, observed.Stored.HostClock.Kind);
        Assert.Null(observed.Model.FindProperty(nameof(TimestampEdge.HostClock))!.GetValueConverter());

        if (hostConverter)
        {
            Assert.Same(NormalUtcCodec.Converter, observed.Declared);
            Assert.Equal(
                DateTimeKind.Utc,
                Assert.IsType<DateTime>(observed.Declared!.ConvertToProvider(timestamp.Expected))
                    .Kind);
        }
        else
        {
            Assert.Null(observed.Declared);
        }

        Assert.Empty(timestamp.Host.ChangeTracker.Entries());
        Assert.Same(timestamp.Transaction, timestamp.Host.Database.CurrentTransaction);
    }

    private static DateTime InterpretInput(
        DateTime value
    ) => DateTime.SpecifyKind(value.AddHours(-2), DateTimeKind.Utc);

    private static async Task<(DateTime Start, DateTime End, DateTime Host)> ReadNativeAsync(
        DbContext host,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();

        // WHY: This oracle reads the stored native clock fields without applying EF or Graph converters.
        command.CommandText = "SELECT \"StartUtc\",\"EndUtc\",\"HostClock\" FROM \"TimestampEdges\" WHERE \"Id\"=10";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));

        return (reader.GetDateTime(0), reader.GetDateTime(1), reader.GetDateTime(2));
    }

    /// <summary>Holds one seeded timestamp edge, its explicit structural view and the arranged window.</summary>
    private sealed record TimestampCase(
        DbContext Host,
        IDbContextTransaction Transaction,
        GraphScope<long, long, long> Scope,
        DateTime Expected,
        DateTime HostClock,
        DateTime Start,
        DateTime End
    );

    /// <summary>Holds what EF, Graph and the native oracle read back after the replacement.</summary>
    private sealed record TimestampObservation(
        TimestampEdge Stored,
        long Included,
        long RawIncluded,
        long Excluded,
        (DateTime Start, DateTime End, DateTime Host) Oracle,
        IEntityType Model,
        ValueConverter? Declared
    );

    private sealed class TimestampContext<TCodec>
        : DbContext
    {
        public TimestampContext(
            DbContextOptions<TimestampContext<TCodec>> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<TimestampNode>()
                .ToTable("TimestampNodes")
                .HasKey(node => node.Id);

            model
                .Entity<TimestampNode>()
                .Property(node => node.Id)
                .ValueGeneratedNever();

            var edges = model.Entity<TimestampEdge>();
            edges
                .ToTable("TimestampEdges")
                .HasKey(edge => edge.Id);

            edges
                .Property(edge => edge.Id)
                .ValueGeneratedNever();

            edges
                .Property(edge => edge.StartUtc)
                .HasColumnType("timestamp(6) without time zone");

            edges
                .Property(edge => edge.EndUtc)
                .HasColumnType("timestamp(6) without time zone");

            edges
                .Property(edge => edge.HostClock)
                .HasColumnType("timestamp(6) without time zone");

            if (typeof(TCodec) == typeof(NormalUtcCodec))
            {
                edges
                    .Property(edge => edge.StartUtc)
                    .HasConversion(NormalUtcCodec.Converter);

                edges
                    .Property(edge => edge.EndUtc)
                    .HasConversion(NormalUtcCodec.Converter);
            }

            model.HasGraph<TimestampGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.postgres.utc-timestamp")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Time(time => time.UseInputConverter(InterpretInput));
                graph.Nodes<TimestampNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<TimestampEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target)
                    .Validity(validity => validity
                        .SingleInterval(row => row.StartUtc, row => row.EndUtc)
                        .HasPresence(row => row.Present)));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class TimestampGraph : GraphAccess<long, long, long>;

    private sealed class NoCodec;

    private sealed class NormalUtcCodec
    {
        internal static readonly ValueConverter<DateTime, DateTime> Converter = new(
            value => value.ToUniversalTime(),
            value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class TimestampNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class TimestampEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
        public DateTime? StartUtc { get; set; }
        public DateTime? EndUtc { get; set; }
        public bool Present { get; set; }
        public DateTime HostClock { get; set; }
    }
}
