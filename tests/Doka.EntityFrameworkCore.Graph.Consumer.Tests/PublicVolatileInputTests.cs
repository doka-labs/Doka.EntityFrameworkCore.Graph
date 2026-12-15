namespace Doka.Graph.Consumer.Tests;

/// <summary>Qualifies native MySQL/MariaDB scalar-input semantics using only public Graph and EF APIs.</summary>
public sealed class PublicVolatileInputTests
{
    private const int InputCount = 8;
    private readonly ConsumerDatabaseFixture _fixture;

    public PublicVolatileInputTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets volatile and constant inputs, including changed values on cached native queries.</summary>
    public static TheoryData<string, int> InputCases
    {
        get
        {
            var cases = new TheoryData<string, int>();

            var targets = MariaDbTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                for (var kind = 0; kind < 4; kind++)
                {
                    cases.Add(target.Alias, kind);
                }
            }

            return cases;
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Preserves shared native values, multiplicity, native parameters, and private cleanup.</summary>
    [Theory]
    [MemberData(nameof(InputCases))]
    public async Task ToListAsync_PublicNativeInput_PreservesActualSharedValuesAndReleasesPrivateTables(
        string target,
        int kind
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var commands = new TemporaryCreates();
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host = database.CreateContext<VolatileContext>(options => new VolatileContext(
            new DbContextOptionsBuilder<VolatileContext>(options).AddInterceptors(commands)
                .Options));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        AddVolatileRows(host);
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        long offset = kind == 1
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

        var constants = kind >= 2;
        long constantKey = 401;
        var initialSample = kind == 3
            ? 0.125d
            : 0.25d;

        var supplied = GraphValue.Specified(new Payload(initialSample, initialSample));
        var inputs = constants
            ? host.Inputs.Select(row => new GraphDataInput<NamedEdgeInput<long, long>, Payload>(

                // WHY: Inputs intentionally change only between fully awaited executions to verify fresh parameter
                // capture.
                // ReSharper disable once AccessToModifiedClosure
                new NamedEdgeInput<long, long>(constantKey, new EdgeInput<long>(1, 2)),

                // WHY: Inputs intentionally change only between fully awaited executions to verify fresh parameter
                // capture.
                // ReSharper disable once AccessToModifiedClosure
                supplied))
            : sampled.Select(row => new GraphDataInput<NamedEdgeInput<long, long>, Payload>(

                // WHY: Inputs intentionally change only between fully awaited executions to verify fresh parameter
                // capture.
                // ReSharper disable once AccessToModifiedClosure
                new NamedEdgeInput<long, long>(row.Id + offset, new EdgeInput<long>(1, 2)),
                GraphValue.Specified(new Payload(row.Sample, row.Sample))));

        var operation = host
            .Graph<VolatileGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .WithData(VolatileGraph.Data)
            .AddNamedEdgesFrom(inputs);

        commands.Armed = true;
        GraphAddBatchReceipt? initial = null;

        if (kind is 1 or 3)
        {
            initial = await operation.ExecuteAsync(cancellationToken);

            if (kind == 1)
            {
                offset = 0;
            }
            else
            {
                constantKey = 402;
                supplied = GraphValue.Specified(new Payload(0.25d, 0.25d));
            }
        }

        // Act
        var oracle = await inputs.ToListAsync(cancellationToken);
        var receipt = await operation.ExecuteAsync(cancellationToken);
        var stored = await host
            .Edges
            .AsNoTracking()
            .Where(row => constants || row.Id <= InputCount)
            .OrderBy(row => row.Id)
            .Select(row => new Payload(row.First, row.Same))
            .ToListAsync(cancellationToken);

        var absent = await ObserveAbsentAsync(host, commands.Addresses, cancellationToken);

        // Assert
        Assert.Equal(InputCount, oracle.Count);
        Assert.All(oracle, row => Assert.Equal(row.Data.Value.First, row.Data.Value.Same));
        Assert.Equal(
            constants
                ? new GraphAddBatchReceipt(1, InputCount - 1)
                : new GraphAddBatchReceipt(InputCount, 0),
            receipt);

        Assert.Equal(
            true switch
            {
                _ when kind == 3 => 2,
                _ when constants => 1,
                _ => InputCount,
            },
            stored.Count);

        Assert.All(stored, row => Assert.Equal(row.First, row.Same));
        Assert.All(stored, row => Assert.InRange(row.First, 0d, 1d));

        if (kind is 1 or 3)
        {
            Assert.Equal(
                constants
                    ? new GraphAddBatchReceipt(1, InputCount - 1)
                    : new GraphAddBatchReceipt(InputCount, 0),
                initial);
        }

        if (kind == 3)
        {
            Assert.Equal(0.125d, stored[0].First);
            Assert.Equal(0.25d, stored[1].First);
        }

        Assert.NotEmpty(commands.Addresses);
        Assert.Equal(commands.Addresses.Count, absent);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private static void AddVolatileRows(
        VolatileContext host
    )
    {
        host.Nodes.AddRange(new VolatileNode { Id = 1 }, new VolatileNode { Id = 2 });

        for (var index = 0; index < InputCount; index++)
        {
            host.Inputs.Add(new VolatileSeed { Id = index + 1 });
        }
    }

    private static async Task<int> ObserveAbsentAsync(
        DbContext host,
        IReadOnlyCollection<string> addresses,
        CancellationToken cancellationToken
    )
    {
        var absent = 0;

        foreach (var address in addresses)
        {
            await using var command = host
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.Transaction = (host.Database.CurrentTransaction
                    ?? throw new InvalidOperationException("Cleanup requires its original Host transaction."))
                .GetDbTransaction();

            command.CommandText = $$"""SELECT COUNT(*) FROM {{address}}""";

            try
            {
                _ = await command.ExecuteScalarAsync(cancellationToken);
            }
            catch (MySqlException failure) when (failure.Number == 1146)
            {
                absent++;
            }
        }

        return absent;
    }

    private sealed class TemporaryCreates : DbCommandInterceptor
    {
        internal bool Armed { get; set; }
        internal HashSet<string> Addresses { get; } = new(StringComparer.Ordinal);

        /// <inheritdoc />
        public override int NonQueryExecuted(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result
        )
        {
            Capture(command.CommandText);

            return result;
        }

        /// <inheritdoc />
        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            Capture(command.CommandText);

            return ValueTask.FromResult(result);
        }

        private void Capture(
            string sql
        )
        {
            const string prefix = "CREATE TEMPORARY TABLE ";

            if (!Armed
                || !sql.StartsWith(prefix, StringComparison.Ordinal))
            {
                return;
            }

            // WHY: The public completion callback supplies the exact generated, quoted address.
            // A native point query later proves absence; counting DROP statements would not prove cleanup.
            var end = sql.IndexOf(' ', prefix.Length);

            if (end > prefix.Length)
            {
                Addresses.Add(sql[prefix.Length..end]);
            }
        }
    }

    private sealed class VolatileContext : DbContext
    {
        public VolatileContext(
            DbContextOptions<VolatileContext> options
        ) : base(options) { }

        internal DbSet<VolatileNode> Nodes => Set<VolatileNode>();
        internal DbSet<VolatileEdge> Edges => Set<VolatileEdge>();
        internal DbSet<VolatileSeed> Inputs => Set<VolatileSeed>();

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<VolatileNode>()
                .ToTable("VolatileNodes")
                .HasKey(row => row.Id);

            model
                .Entity<VolatileNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<VolatileEdge>()
                .ToTable("VolatileEdges")
                .HasKey(row => row.Id);

            model
                .Entity<VolatileEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<VolatileSeed>()
                .ToTable("VolatileInputs")
                .HasKey(row => row.Id);

            model
                .Entity<VolatileSeed>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model.HasGraph<VolatileGraph>(graph =>
            {
                graph
                    .HasIdentity("consumer.native-volatile-input")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<VolatileNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<VolatileEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target)
                    .HasData(
                        VolatileGraph.Data,
                        data => data
                            .Map(value => value.First, row => row.First)
                            .Map(value => value.Same, row => row.Same)));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class VolatileGraph : GraphAccess<long, long, long>
    {
        internal static GraphData<Payload> Data { get; } = new("consumer.native-volatile-data");
    }

    private sealed record Payload(
        double First,
        double Same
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
        public double First { get; set; }
        public double Same { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class VolatileSeed
    {
        public long Id { get; set; }
    }
}
