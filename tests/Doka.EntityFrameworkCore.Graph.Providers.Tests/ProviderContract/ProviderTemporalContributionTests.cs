namespace Doka.Graph.Providers.Tests;

/// <summary>Checks that profile replacement preserves independently owned duration contributions.</summary>
public sealed class ProviderTemporalContributionTests
{
    private static readonly DateTime s_epoch = new(
        2026,
        1,
        1,
        0,
        0,
        0,
        DateTimeKind.Utc);

    private static readonly GraphDurations s_profile = new("providers.independent-duration");
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderTemporalContributionTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Rewrites graph-owned domains while retaining an equal independent middle contribution.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ReplaceProfileAsync_Replacement_WritesOnlyOutsideIndependentlyOwnedProfileDomains(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<ContributionContext>(options => new ContributionContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await SeedAsync(host, cancellationToken);
        var replacement = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(new GraphTimeWindow(null, null), TimeSpan.FromSeconds(5)),
        ]);

        var writer = host
            .Graph<ContributionGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .Edge(10L)
            .WithDurations(s_profile);

        // Act
        var receipt = await writer.ReplaceProfileAsync(replacement, cancellationToken);
        var owned = await host
            .Set<ContributionSection<Owned>>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var independent = await host
            .Set<ContributionSection<Independent>>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.Equal(2, owned.Count);
        Assert.All(owned, section => Assert.Equal(TimeSpan.FromSeconds(5), section.Duration));
        Assert.Contains(owned, section => section.StartUtc is null && section.EndUtc == s_epoch);
        Assert.Contains(owned, section => section.StartUtc == s_epoch.AddHours(1) && section.EndUtc is null);
        Assert.Equal(1L, independent.Id);
        Assert.Equal(s_epoch, independent.StartUtc);
        Assert.Equal(s_epoch.AddHours(1), independent.EndUtc);
        Assert.Equal(TimeSpan.FromSeconds(5), independent.Duration);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>An attempted independent function change leaves every persisted section unchanged.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ReplaceProfileAsync_ConflictingIndependentProfileReplacement_IsRejectedAtomically(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<ContributionContext>(options => new ContributionContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await SeedAsync(host, cancellationToken);
        var replacement = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(new GraphTimeWindow(null, null), TimeSpan.FromSeconds(6)),
        ]);

        var writer = host
            .Graph<ContributionGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .Edge(10L)
            .WithDurations(s_profile);

        // Act
        var failure = await Record.ExceptionAsync(() => writer.ReplaceProfileAsync(replacement, cancellationToken));
        var owned = await host
            .Set<ContributionSection<Owned>>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var independent = await host
            .Set<ContributionSection<Independent>>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        var rejected = Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejected.Reason);
        Assert.Equal(2, owned.Count);
        Assert.All(owned, section => Assert.Equal(TimeSpan.FromSeconds(10), section.Duration));
        Assert.Equal(TimeSpan.FromSeconds(5), independent.Duration);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Explicit replacement clears recurrence contributions despite equal effective coverage.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ReplaceAsync_EqualEffectiveCoverage_DoesNotSuppressAnExplicitRecurrenceClear(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(database, host, cancellationToken, ProviderSeed.Edge(11, 1, 4));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var edge = ProviderSeed
            .Writer(host)
            .Edge(11);

        await edge.Availability.ReplaceAsync(GraphWindowSet.Empty, cancellationToken);
        host.UtcRules.Add(
            new ProviderUtcRule
            {
                Id = 701,
                EdgeId = 11,
                StartUtc = s_epoch,
                EndUtc = s_epoch.AddHours(1),
                Period = TimeSpan.FromDays(1),
                Count = 1,
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();

        // Act
        var receipt =
            await edge.Availability.ReplaceAsync(ProviderSeed.Windows(s_epoch, s_epoch.AddHours(1)), cancellationToken);

        var rules = await host
            .UtcRules
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var windows = await host
            .EdgeWindows
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.Empty(rules);
        var persisted = Assert.Single(windows);
        Assert.Equal(s_epoch, persisted.StartUtc);
        Assert.Equal(s_epoch.AddHours(1), persisted.EndUtc);
    }

    private static async Task SeedAsync(
        ContributionContext host,
        CancellationToken cancellationToken
    )
    {
        host.AddRange(
            new ContributionNode { Id = 1 },
            new ContributionNode { Id = 2 },
            new ContributionEdge
            {
                Id = 10,
                Source = 1,
                Target = 2,
            });

        host.AddRange(
            new ContributionSection<Owned>
            {
                EdgeId = 10,
                StartUtc = null,
                EndUtc = s_epoch,
                Duration = TimeSpan.FromSeconds(10),
            },
            new ContributionSection<Owned>
            {
                EdgeId = 10,
                StartUtc = s_epoch.AddHours(1),
                EndUtc = null,
                Duration = TimeSpan.FromSeconds(10),
            },
            new ContributionSection<Independent>
            {
                Id = 1,
                EdgeId = 10,
                StartUtc = s_epoch,
                EndUtc = s_epoch.AddHours(1),
                Duration = TimeSpan.FromSeconds(5),
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
    }

    private sealed class ContributionContext : DbContext
    {
        public ContributionContext(
            DbContextOptions<ContributionContext> options
        )
            : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<ContributionNode>()
                .ToTable("ContributionNodes")
                .HasKey(row => row.Id);

            model
                .Entity<ContributionNode>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<ContributionEdge>()
                .ToTable("ContributionEdges")
                .HasKey(row => row.Id);

            model
                .Entity<ContributionEdge>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<ContributionSection<Owned>>()
                .ToTable("OwnedDurationSections")
                .HasKey(row => row.Id);

            model
                .Entity<ContributionSection<Independent>>()
                .ToTable("HostDurationSections")
                .HasKey(row => row.Id);

            model
                .Entity<ContributionSection<Independent>>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<ContributionSection<Owned>>()
                .Property(row => row.Duration)
                .HasConversion<long>();

            model
                .Entity<ContributionSection<Independent>>()
                .Property(row => row.Duration)
                .HasConversion<long>();

            model
                .Entity<ContributionSection<Owned>>()
                .Property(row => row.Kind)
                .HasConversion<byte>();

            model
                .Entity<ContributionSection<Independent>>()
                .Property(row => row.Kind)
                .HasConversion<byte>();

            model.HasGraph<ContributionGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.independent-profile")
                    .FixedInstance(1L)
                    .IsDirected()
                    .IsMultigraph();

                graph.Nodes<ContributionNode>(node => node.HasNodeKey(row => row.Id));
                graph.Edges<ContributionEdge>(edge => edge
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.Source)
                    .HasTarget(row => row.Target)
                    .Durations(
                        s_profile,
                        duration => duration
                            .Segments<ContributionSection<Owned>>(section => section
                                .GraphOwnedRows()
                                .HasEdgeKey(row => row.EdgeId)
                                .HasWindow(row => row.StartUtc, row => row.EndUtc)
                                .HasKind(row => row.Kind)
                                .HasBaseDuration(row => row.Duration))
                            .Segments<ContributionSection<Independent>>(section => section
                                .HasEdgeKey(row => row.EdgeId)
                                .HasWindow(row => row.StartUtc, row => row.EndUtc)
                                .HasKind(row => row.Kind)
                                .HasBaseDuration(row => row.Duration))));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ContributionGraph : GraphAccess<long, long, long>;

    private sealed class Owned;

    private sealed class Independent;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ContributionNode
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ContributionEdge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class ContributionSection<TTag>
    {
        public long Id { get; set; }
        public long EdgeId { get; set; }
        public DateTime? StartUtc { get; set; }
        public DateTime? EndUtc { get; set; }
        public GraphDurationSectionKind Kind { get; set; }
        public TimeSpan Duration { get; set; }
    }
}
