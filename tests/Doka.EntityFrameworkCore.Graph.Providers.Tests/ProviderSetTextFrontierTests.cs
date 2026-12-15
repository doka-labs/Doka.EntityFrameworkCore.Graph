namespace Doka.Graph.Providers.Tests;

/// <summary>Verifies set expansion across complete SQLite text-key boundaries.</summary>
public sealed class ProviderSetTextFrontierTests
{
    [Fact]
    public async Task ToListAsync_AllOriginsWithCycles_UsesNativeClosureAndSeeksBetweenPages()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new CommandProbe();
        await using var host = await CreateAsync(probe, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);

        // Act
        var pairs = await host
            .Graph<Membership>()
            .InGraph("one")
            .Structural()
            .ConnectionsFrom(_ => true)
            .IncludingCyclicSelfPairs()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(520, pairs.Count);
        Assert.Equal(260, pairs.Count(pair => pair.IsDirect));
        Assert.Contains(pairs, pair => pair.Source.Key == "A" && pair.Target.Key == "A" && !pair.IsDirect);
        Assert.DoesNotContain(pairs, pair => pair.Target.Key == "foreign");
        Assert.True(probe.Recursive);
        Assert.True(probe.CountedClosure);
        Assert.True(probe.NativeFacts);
        Assert.False(probe.Offset);
    }

    [Fact]
    public async Task ToListAsync_RestrictedOrigins_SeeksThroughAllIncidentPages()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new CommandProbe();
        await using var host = await CreateAsync(probe, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);

        // Act
        var pairs = await host
            .Graph<Membership>()
            .InGraph("one")
            .Structural()
            .ConnectionsFrom(node => node.Key == "A")
            .IncludingCyclicSelfPairs()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(260, pairs.Count);
        Assert.Equal(259, pairs.Count(pair => pair.IsDirect));
        Assert.False(probe.Recursive);
        Assert.True(probe.EdgePages > 1);
        Assert.False(probe.Offset);
    }

    [Fact]
    public async Task ToListAsync_MissingNeighborAnchor_ReportsReferenceFailure()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new CommandProbe();
        await using var host = await CreateAsync(probe, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => host
            .Graph<Membership>()
            .InGraph("one")
            .Structural()
            .OutgoingNeighborsOf("foreign")
            .ToListAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphReferenceRole.Node,
            Assert.IsType<GraphReferenceException>(failure)
                .Role);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Fact]
    public async Task ToListAsync_DanglingDestination_RejectsTheOriginalInsteadOfDroppingItsRow()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new CommandProbe();
        await using var host = await CreateAsync(probe, cancellationToken);

        // WHY: Simulate an out-of-band orphan on this isolated connection to exercise the integrity guard.
        await host.Database.ExecuteSqlRawAsync(
            """
            PRAGMA foreign_keys = OFF;
            INSERT INTO "Links" ("Inventory", "Origin", "Destination") VALUES ('one', 'A', 'foreign');
            PRAGMA foreign_keys = ON;
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => host
            .Graph<Membership>()
            .InGraph("one")
            .Structural()
            .ConnectionsFrom(_ => true)
            .IncludingCyclicSelfPairs()
            .ToListAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.EndpointIntegrityViolation,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.False(probe.Recursive);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ToListAsync_SingleNeighborLookup_UsesOnlyTheResultRole(
        bool forward
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new CommandProbe();
        await using var host = await CreateAsync(probe, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var scope = host
            .Graph<Membership>()
            .InGraph("one")
            .Structural();

        // Act
        var results = await (forward
            ? scope.OutgoingNeighborsOf("A")
            : scope.IncomingNeighborsOf("B")).ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            forward
                ? 259
                : 1,
            results.Count);

        Assert.DoesNotContain(results, item => item.Key == "foreign");
        Assert.False(probe.Offset);
        Assert.Equal(1, probe.CreatedRoles);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_ReturnEdgeAcrossFanOut_ExpandsFromIndexedPairSets(
        bool journal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new CommandProbe();
        await using var host = await CreateAsync(probe, cancellationToken, journal);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<Membership>()
            .InGraph("one")
            .Structural()
            .Mutations();

        var delta = writer
            .ReachabilityDelta()
            .IncludingCyclicSelfPairs();

        var added = 0;
        var removed = 0;
        host.Add(new Link("one", "0000", "A"));

        // Act
        await writer
            .WithReachabilityDelta(delta)
            .WithDirectChanges()
            .ExecuteAsync(
                async (_, writeCancellationToken) => await host.SaveGraphHostChangesAsync(
                    host.SaveChangesAsync,
                    writeCancellationToken),
                async (effects, readCancellationToken) =>
                {
                    added = (await effects.Reachability!.Added.ToListAsync(readCancellationToken)).Count;
                    removed = (await effects.Reachability.Removed.ToListAsync(readCancellationToken)).Count;
                },
                cancellationToken);

        // Assert
        Assert.Equal(260, added);
        Assert.Equal(0, removed);

        // WHY: Counts alone cannot distinguish a bounded lookup from a principal cross product.
        // Check the actual statement on the connection without a machine-dependent time gate.
        var sql = Assert.Single(probe.Deltas);
        Assert.Equal(journal, sql.Contains("dg_journal_removed", StringComparison.Ordinal));
        Assert.Equal(journal, sql.Contains("dg_journal_added", StringComparison.Ordinal));
        Assert.Contains("dg_before_pairs AS MATERIALIZED", sql, StringComparison.Ordinal);
        Assert.Contains("dg_after_pairs AS MATERIALIZED", sql, StringComparison.Ordinal);
        Assert.Contains("CROSS JOIN (SELECT \"c0\" AS \"Inventory\"", sql, StringComparison.Ordinal);
        Assert.Contains("CROSS JOIN \"Member\" AS t ON", sql, StringComparison.Ordinal);
        Assert.Contains("CROSS JOIN (SELECT \"O0\", \"K0\" FROM dg_before_pairs)", sql, StringComparison.Ordinal);
    }

    private static async Task<DbContext> CreateAsync(
        CommandProbe probe,
        CancellationToken cancellationToken,
        bool journal = false
    )
    {
        var options = new DbContextOptionsBuilder().UseSqlite(
                "Data Source=:memory:;Pooling=False",
                native => native.UseGraphs())
            .Options;

        var host = journal
            ? new JournalContext(options)
            : new MembershipContext(options);

        try
        {
            await host.Database.OpenConnectionAsync(cancellationToken);
            await host.Database.EnsureCreatedAsync(cancellationToken);
            host.AddRange(new Tenant("one"), new Tenant("two"));
            host.AddRange(new Member("one", "A"), new Member("one", "B"));
            host.AddRange(new Member("two", "A"), new Member("two", "foreign"));
            host.AddRange(new Link("one", "A", "B"), new Link("one", "B", "A"));
            host.Add(new Link("two", "A", "foreign"));

            for (var index = 0; index < 258; index++)
            {
                var key = index.ToString("D4", CultureInfo.InvariantCulture);
                host.Add(new Member("one", key));
                host.Add(new Link("one", "A", key));
            }

            await host.SaveChangesAsync(cancellationToken);
            host.ChangeTracker.Clear();
            var connection = (SqliteConnection)host.Database.GetDbConnection();

            // WHY: Private role commands execute directly on this nonpooled connection, outside EF interceptors.
            raw.sqlite3_trace(connection.Handle, (_, sql) => probe.Observe(sql), null);

            return host;
        }
        catch
        {
            await host.DisposeAsync();

            throw;
        }
    }

    private sealed class Membership : GraphAccess<string, string>;

    private sealed record Tenant(string Id);

    private sealed record Member(
        string Inventory,
        string Id
    );

    private sealed record Link(
        string Inventory,
        string Origin,
        string Destination
    );

    private sealed class JournalContext : MembershipContext
    {
        public JournalContext(
            DbContextOptions options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            base.OnModelCreating(model);
            model.HasGraph<Membership>(graph => graph.PreferChangeJournal());
        }
    }

    private class MembershipContext : DbContext
    {
        public MembershipContext(
            DbContextOptions options
        ) : base(options) { }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<Tenant>()
                .HasKey(row => row.Id);

            model
                .Entity<Member>()
                .HasKey(row => new
                {
                    row.Inventory,
                    row.Id,
                });

            model
                .Entity<Link>()
                .ToTable("Links")
                .HasKey(row => new
                {
                    row.Inventory,
                    row.Origin,
                    row.Destination,
                });

            model.HasGraph<Membership>(graph =>
            {
                graph
                    .HasIdentity("test.text-frontier")
                    .IsDirected()
                    .AllowSelfEdges();

                graph.Instances<Tenant>(source => source.HasGraphKey(row => row.Id));
                graph.Nodes<Member>(source => source
                    .HasGraphKey(row => row.Inventory)
                    .HasNodeKey(row => row.Id));

                graph.Edges<Link>(source => source
                    .HasGraphKey(row => row.Inventory)
                    .HasSource(row => row.Origin)
                    .HasTarget(row => row.Destination));
            });
        }
    }

    private sealed class CommandProbe
    {
        private bool _countedBefore;
        private bool _expectCountAfter;

        internal bool CountedClosure { get; private set; }
        internal int EdgePages { get; private set; }
        internal int CreatedRoles { get; private set; }
        internal bool NativeFacts { get; private set; }
        internal bool Recursive { get; private set; }
        internal bool Offset { get; private set; }
        internal List<string> Deltas { get; } = [];

        internal void Observe(
            string sql
        )
        {
            if (sql.Contains("dg_sources", StringComparison.Ordinal))
            {
                Deltas.Add(sql);
            }

            if (sql.Contains("\"Links\"", StringComparison.Ordinal))
            {
                NativeFacts |= sql.StartsWith("INSERT INTO", StringComparison.Ordinal);
                EdgePages++;
                Offset |= sql.Contains(" OFFSET ", StringComparison.Ordinal);
            }

            // WHY: Unknown closure size requires native Int64 counts on both sides of the actual write.
            var counted = sql.Contains("dgp_owned_count", StringComparison.Ordinal);
            var recursive = sql.Contains("WITH RECURSIVE", StringComparison.Ordinal);
            CountedClosure |= _expectCountAfter && counted;
            _expectCountAfter = _countedBefore && recursive;
            _countedBefore = counted;
            Recursive |= recursive;

            if (sql.StartsWith("CREATE TEMPORARY TABLE", StringComparison.Ordinal))
            {
                CreatedRoles++;
            }
        }
    }
}
