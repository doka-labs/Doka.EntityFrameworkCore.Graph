namespace Doka.Graph.Consumer.Tests;

/// <summary>Qualifies the separate single-presence and required-FIFO representations through public mappings.</summary>
public sealed class RoutingSingleIntervalConsumerTests
{
    private readonly ConsumerDatabaseFixture _fixture;

    public RoutingSingleIntervalConsumerTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>
    /// Rejects a disconnected single-interval result distinctly and represents empty availability by presence.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task WithdrawAsync_SinglePresence_DistinguishesEmptyUnboundedAndUnrepresentableSplit(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var epoch = RoutingConsumerSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<SingleRoutingContext>(options => new SingleRoutingContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var scope = host
            .Graph<SingleRoutingGraph>()
            .InGraph(1L)
            .Structural();

        var edge = scope
            .Mutations()
            .Edge(11);

        await edge.Availability.ReplaceAsync(RoutingConsumerSeed.Windows(epoch, epoch.AddHours(3)), cancellationToken);
        var before = await edge.ReadVersionAsync(cancellationToken);

        // Act
        var split = await Record.ExceptionAsync(() => edge.Availability.WithdrawAsync(
            RoutingConsumerSeed.Windows(epoch.AddHours(1), epoch.AddHours(2)),
            cancellationToken));

        var same = await edge.ReadVersionAsync(cancellationToken);
        var intact = await host
            .Links
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        await edge.Availability.ReplaceAsync(GraphWindowSet.Empty, cancellationToken);
        var empty = await host
            .Links
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var temporalCount = await scope
            .AsOf(epoch)
            .Edges
            .LongCountAsync(cancellationToken);

        await edge.Availability.ReplaceAsync(GraphWindowSet.Unbounded, cancellationToken);
        var unbounded = await host
            .Links
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var available = await scope
            .AsOf(epoch.AddYears(20))
            .Edges
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.UnrepresentableTemporalResult,
            Assert.IsType<GraphMutationRejectedException>(split)
                .Reason);

        Assert.Equal(before.Export(), same.Export());
        Assert.True(intact.Present);
        Assert.Equal(epoch, intact.StartUtc);
        Assert.Equal(epoch.AddHours(3), intact.EndUtc);
        Assert.False(empty.Present);
        Assert.Equal(11L, empty.Id);
        Assert.Equal("Host link", empty.Label);
        Assert.Equal(0L, temporalCount);
        Assert.True(unbounded.Present);
        Assert.Null(unbounded.StartUtc);
        Assert.Null(unbounded.EndUtc);
        Assert.Equal(1L, available);
    }

    /// <summary>
    /// Rejects nonFIFO and incomplete profiles atomically before owner versions or persisted sections change.
    /// </summary>
    [Theory]
    [MemberData(nameof(PublicMutationContractTests.Targets), MemberType = typeof(PublicMutationContractTests))]
    public async Task ReplaceProfileAsync_RequiredFifoAndCoverage_AreValidatedAtTheActualMutationBoundary(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var epoch = RoutingConsumerSeed.Epoch;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeScim: false);
        await using var host =
            database.CreateContext<SingleRoutingContext>(options => new SingleRoutingContext(options));

        await SeedAsync(host, cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var edge = host
            .Graph<SingleRoutingGraph>()
            .InGraph(1L)
            .Structural()
            .Mutations()
            .Edge(11);

        var before = await edge.ReadVersionAsync(cancellationToken);
        var nonFifo = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(new GraphTimeWindow(null, epoch), TimeSpan.FromSeconds(100)),
            new GraphDurationSection.Constant(new GraphTimeWindow(epoch, null), TimeSpan.Zero),
        ]);

        var gap = GraphDurationProfile.Create(
            [new GraphDurationSection.Constant(new GraphTimeWindow(epoch, epoch.AddHours(1)), TimeSpan.Zero)]);

        // Act
        var fifoFailure = await Record.ExceptionAsync(() => edge
            .WithDurations(SingleRoutingGraph.Profile)
            .ReplaceProfileAsync(nonFifo, cancellationToken));

        var coverageFailure = await Record.ExceptionAsync(() => edge
            .WithDurations(SingleRoutingGraph.Profile)
            .ReplaceProfileAsync(gap, cancellationToken));

        var after = await edge.ReadVersionAsync(cancellationToken);
        var section = await host
            .Sections
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var result = await host
            .Graph<SingleRoutingGraph>()
            .InGraph(1L)
            .JourneysBetween(
                1,
                4,
                SingleRoutingGraph.Profile,
                GraphEdgeAvailabilityRule.AtDeparture,
                JourneyWaiting.Forbidden)
            .DepartAt(epoch)
            .EarliestArrivalAsync(cancellationToken);

        // Assert
        Assert.False(nonFifo.IsFifo);
        Assert.Equal(
            GraphDurationFailureReason.NonFifo,
            Assert.IsType<GraphDurationException>(fifoFailure)
                .DurationReason);

        if (coverageFailure is not GraphMutationRejectedException)
        {
            Assert.Fail("Expected duration coverage rejection. Observed: " + coverageFailure);
        }

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(coverageFailure)
                .Reason);

        Assert.Equal(before.Export(), after.Export());
        Assert.Equal(TimeSpan.FromSeconds(1), section.BaseDuration);
        Assert.Null(section.StartUtc);
        Assert.Null(section.EndUtc);
        Assert.Equal(epoch.AddSeconds(1), result.Journey!.ArrivalUtc);
    }

    private static async Task SeedAsync(
        SingleRoutingContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var scope = host
            .Graph<SingleRoutingGraph>()
            .InGraph(1L)
            .Structural();

        await scope
            .Maintenance()
            .RebuildAsync(cancellationToken);

        host.Stops.AddRange(new SingleRoutingStop { Id = 1 }, new SingleRoutingStop { Id = 4 });
        host.Links.Add(
            new SingleRoutingLink
            {
                Id = 11,
                Source = 1,
                Target = 4,
                Present = true,
                Label = "Host link",
            });

        host.Sections.Add(
            new RoutingDurationSection
            {
                LinkId = 11,
                Kind = GraphDurationSectionKind.Constant,
                BaseDuration = TimeSpan.FromSeconds(1),
                OriginUtc = RoutingConsumerSeed.Epoch,
                ElapsedTicks = 1,
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        await scope
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        host.ChangeTracker.Clear();
    }
}

internal sealed class SingleRoutingContext : DbContext
{
    public SingleRoutingContext(
        DbContextOptions<SingleRoutingContext> options
    )
        : base(options) { }

    internal DbSet<SingleRoutingStop> Stops => Set<SingleRoutingStop>();
    internal DbSet<SingleRoutingLink> Links => Set<SingleRoutingLink>();
    internal DbSet<RoutingDurationSection> Sections => Set<RoutingDurationSection>();

    protected override void OnModelCreating(
        ModelBuilder model
    )
    {
        model
            .Entity<SingleRoutingStop>()
            .ToTable("SingleStops")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<SingleRoutingStop>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var link = model.Entity<SingleRoutingLink>();
        link
            .ToTable("SingleLinks")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        link
            .Property(row => row.Id)
            .ValueGeneratedNever();

        link
            .Property(row => row.Label)
            .HasMaxLength(120);

        var section = model.Entity<RoutingDurationSection>();
        section
            .ToTable("SingleSections")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        section
            .Property(row => row.Kind)
            .HasConversion<byte>();

        section
            .Property(row => row.BaseDuration)
            .HasConversion<long>()
            .HasColumnType("bigint");

        foreach (var entity in model.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties())
            {
                if (property.ClrType == typeof(DateTime)
                    || property.ClrType == typeof(DateTime?))
                {
                    property.SetColumnType("datetime(6)");
                }
            }
        }

        model.HasGraph<SingleRoutingGraph>(graph =>
        {
            graph
                .HasIdentity("routing.single")
                .FixedInstance(1L)
                .IsDirected()
                .IsMultigraph();

            graph.PrivateInstanceProofs(proof => proof
                .Version()
                .Incarnation()
                .ToTable("SingleInstanceProofs"));

            graph.Nodes<SingleRoutingStop>(node => node
                .HasNodeKey(row => row.Id)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("SingleStopProofs")));

            graph.Edges<SingleRoutingLink>(edge => edge
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.Source)
                .HasTarget(row => row.Target)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("SingleLinkProofs"))
                .Validity(validity => validity
                    .SingleInterval(row => row.StartUtc, row => row.EndUtc)
                    .HasPresence(row => row.Present))
                .Durations(
                    SingleRoutingGraph.Profile,
                    duration => duration
                        .RequireFifo()
                        .Segments<RoutingDurationSection>(row => row
                            .GraphOwnedRows()
                            .HasEdgeKey(value => value.LinkId)
                            .HasWindow(value => value.StartUtc, value => value.EndUtc)
                            .HasKind(value => value.Kind)
                            .HasBaseDuration(value => value.BaseDuration)
                            .HasLinearOrigin(value => value.OriginUtc)
                            .HasLinearRate(value => value.ChangeTicks, value => value.ElapsedTicks))));
        });
    }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class SingleRoutingGraph : GraphAccess<long, long, long>
{
    internal static GraphDurations Profile { get; } = new("single.fifo");
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class SingleRoutingStop
{
    public long Id { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class SingleRoutingLink
{
    public long Id { get; set; }
    public long Source { get; set; }
    public long Target { get; set; }
    public string Label { get; set; } = string.Empty;
    public bool Present { get; set; }
    public DateTime? StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }
}
