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
    public Task VerifyAsync_TimestampWithoutTimeZone_PreservesGraphUtcAndExistingHostContracts(
        string target,
        bool hostConverter,
        bool unspecified
    ) => hostConverter
        ? VerifyAsync<NormalUtcCodec>(target, unspecified, TestContext.Current.CancellationToken)
        : VerifyAsync<NoCodec>(
            target,
            unspecified,
            TestContext.Current.CancellationToken
        );

    private async Task VerifyAsync<TCodec>(
        string target,
        bool unspecified,
        CancellationToken cancellationToken
    )
    {
        // Arrange
        var localCancellationToken = cancellationToken;
        await using var database = await _fixture.CreateAsync(target, localCancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<TimestampContext<TCodec>>(options => new TimestampContext<TCodec>(options));

        await host.Database.EnsureCreatedAsync(localCancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            localCancellationToken);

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

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, localCancellationToken);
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

        // Act
        // WHY: A window set is already canonical when passed to Graph; interpret raw input at
        // its creation boundary with the same policy rather than the local-machine default.
        var receipt = await scope
            .Mutations()
            .Edge(10)
            .Availability
            .ReplaceAsync(
                GraphWindowSet.Create([new GraphTimeWindow(start, end)], s_inputPolicy),
                localCancellationToken);

        var stored = await host
            .Set<TimestampEdge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken: localCancellationToken);

        var included = await scope
            .AsOf(expected)
            .Edges
            .LongCountAsync(localCancellationToken);

        var rawIncluded = await scope
            .AsOf(DateTime.SpecifyKind(expected.AddHours(2), DateTimeKind.Unspecified))
            .Edges
            .LongCountAsync(localCancellationToken);

        var excluded = await scope
            .AsOf(expected.AddHours(1))
            .Edges
            .LongCountAsync(localCancellationToken);

        var oracle = await ReadNativeAsync(host, localCancellationToken);
        var model = host
            .GetService<IDesignTimeModel>()
            .Model
            .FindEntityType(typeof(TimestampEdge))!;

        var declared = model.FindProperty(nameof(TimestampEdge.StartUtc))!.GetValueConverter();

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.Equal(expected.Ticks, stored.StartUtc!.Value.Ticks);
        Assert.Equal(
            expected.AddHours(1)
                .Ticks,
            stored.EndUtc!.Value.Ticks);

        Assert.Equal(DateTimeKind.Utc, stored.StartUtc.Value.Kind);
        Assert.Equal(DateTimeKind.Utc, stored.EndUtc.Value.Kind);
        Assert.Equal(1L, included);
        Assert.Equal(1L, rawIncluded);
        Assert.Equal(0L, excluded);
        Assert.Equal(expected.Ticks, oracle.Start.Ticks);
        Assert.Equal(
            expected.AddHours(1)
                .Ticks,
            oracle.End.Ticks);

        Assert.Equal(DateTimeKind.Unspecified, oracle.Start.Kind);
        Assert.Equal(hostClock.Ticks, oracle.Host.Ticks);
        Assert.Equal(hostClock.Ticks, stored.HostClock.Ticks);
        Assert.Equal(DateTimeKind.Unspecified, stored.HostClock.Kind);
        Assert.Null(model.FindProperty(nameof(TimestampEdge.HostClock))!.GetValueConverter());

        if (typeof(TCodec) == typeof(NormalUtcCodec))
        {
            Assert.Same(NormalUtcCodec.Converter, declared);
            Assert.Equal(
                DateTimeKind.Utc,
                Assert.IsType<DateTime>(declared!.ConvertToProvider(expected))
                    .Kind);
        }
        else
        {
            Assert.Null(declared);
        }

        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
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
