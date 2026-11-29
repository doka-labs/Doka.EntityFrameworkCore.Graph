namespace Doka.Graph.Providers.Tests;

/// <summary>Compares process and database boundaries through actual PostgreSQL timestamp(6) transport.</summary>
public sealed class ProviderNodeIndexClockOperandTests
{
    private readonly ProviderDatabaseFixture _fixture;

    /// <summary>Reuses the existing provider fixture and its isolated native database owner.</summary>
    public ProviderNodeIndexClockOperandTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Qualifies both epoch sides on each expressly selected PostgreSQL engine.</summary>
    public static TheoryData<string, bool> Cases
    {
        get
        {
            var result = new TheoryData<string, bool>();
            var targets = ProviderTarget.Selected();

            // WHY: A non-PostgreSQL selection must not accidentally start another provider's container.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                if (targets[index].IsPostgres)
                {
                    result.Add(targets[index].Alias, false);
                    result.Add(targets[index].Alias, true);
                }
            }

            return result;
        }
    }

    /// <summary>Preserves native fine UTC parameter behavior on both sides of the timestamp epoch.</summary>

    // WHY: An explicitly selected non-PostgreSQL family supplies no rows to this PostgreSQL-only theory.
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Cases))]
    public async Task LowerBoundAsync_FineUtcBoundaries_MatchNativeParameterTransport(
        string target,
        bool beforeEpoch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var context = database.CreateContext<ClockContext>(options => new ClockContext(options));
        await context.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var origin = new DateTime(
            beforeEpoch
                ? 1999
                : 2026,
            1,
            1,
            12,
            0,
            0,
            DateTimeKind.Utc);

        context.Add(new Instance { Id = 1 });

        // WHY: Stored points are exact microseconds; only the caller's boundary contains one extra CLR tick.
        for (var index = 0; index < 3; index++)
        {
            context.Add(
                new Node
                {
                    GraphId = 1,
                    Id = index + 1,
                    Clock = origin.AddTicks(index * 10),
                    Time = new TimeOnly(12, 0).Add(TimeSpan.FromTicks(index * 10)),
                    Duration = TimeSpan
                        .FromSeconds(
                            beforeEpoch
                                ? -1
                                : 1)
                        .Add(TimeSpan.FromTicks(index * 10)),
                });
        }

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        var stored = await context
            .Set<Node>()
            .OrderBy(row => row.Id)
            .Select(row => row.Clock)
            .ToArrayAsync(cancellationToken);

        var graph = context
            .Graph<ClockGraph>()
            .InGraph(1);

        using var process = await graph
            .OrderedIndex<DateTime>("clock-process")
            .RefreshAsync(cancellationToken);

        using var native = await graph
            .OrderedIndex<DateTime>("clock-database")
            .RefreshAsync(cancellationToken);

        using var processTime = await graph
            .OrderedIndex<TimeOnly>("time-process")
            .RefreshAsync(cancellationToken);

        using var nativeTime = await graph
            .OrderedIndex<TimeOnly>("time-database")
            .RefreshAsync(cancellationToken);

        using var processDuration = await graph
            .OrderedIndex<TimeSpan>("duration-process")
            .RefreshAsync(cancellationToken);

        using var nativeDuration = await graph
            .OrderedIndex<TimeSpan>("duration-database")
            .RefreshAsync(cancellationToken);

        var timeBoundary = new TimeOnly(12, 0).Add(TimeSpan.FromTicks(1));
        var durationBoundary = TimeSpan
            .FromSeconds(
                beforeEpoch
                    ? -1
                    : 1)
            .Add(TimeSpan.FromTicks(1));

        var boundary = origin.AddTicks(1);

        // Act
        var processLower = await process.LowerBoundAsync(boundary, cancellationToken);
        var nativeLower = await native.LowerBoundAsync(boundary, cancellationToken);
        var processUpper = await process.UpperBoundAsync(boundary, cancellationToken);
        var nativeUpper = await native.UpperBoundAsync(boundary, cancellationToken);

        var processTimeLower = await processTime.LowerBoundAsync(timeBoundary, cancellationToken);
        var nativeTimeLower = await nativeTime.LowerBoundAsync(timeBoundary, cancellationToken);
        var processTimeUpper = await processTime.UpperBoundAsync(timeBoundary, cancellationToken);
        var nativeTimeUpper = await nativeTime.UpperBoundAsync(timeBoundary, cancellationToken);
        var processDurationLower = await processDuration.LowerBoundAsync(durationBoundary, cancellationToken);
        var nativeDurationLower = await nativeDuration.LowerBoundAsync(durationBoundary, cancellationToken);
        var processDurationUpper = await processDuration.UpperBoundAsync(durationBoundary, cancellationToken);
        var nativeDurationUpper = await nativeDuration.UpperBoundAsync(durationBoundary, cancellationToken);

        // Assert
        Assert.Equal(nativeTimeLower?.Reference.Key, processTimeLower?.Reference.Key);
        Assert.Equal(nativeTimeUpper?.Reference.Key, processTimeUpper?.Reference.Key);
        Assert.Equal(nativeDurationLower?.Reference.Key, processDurationLower?.Reference.Key);
        Assert.Equal(nativeDurationUpper?.Reference.Key, processDurationUpper?.Reference.Key);
        Assert.All(stored, value => Assert.Equal(0, value.Ticks % 10));
        Assert.Equal(nativeLower?.Reference.Key, processLower?.Reference.Key);
        Assert.Equal(nativeUpper?.Reference.Key, processUpper?.Reference.Key);
    }

    /// <summary>Uses the same native timestamp codec for explicitly UTC offset-clock boundaries.</summary>

    // WHY: A non-PostgreSQL target selection intentionally supplies no cases to this native-only qualification.
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Cases))]
    public async Task LowerBoundAsync_FineUtcOffsetBoundaries_MatchNativeTransport(
        string target,
        bool beforeEpoch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var context = database.CreateContext<ClockContext>(options => new ClockContext(options));
        await context.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var origin = new DateTimeOffset(
            beforeEpoch
                ? 1999
                : 2026,
            1,
            1,
            12,
            0,
            0,
            TimeSpan.Zero);

        context.Add(new Instance { Id = 1 });

        // WHY: Keep the stored population exactly representable while the requested boundary has a finer tick.
        for (var index = 0; index < 3; index++)
        {
            context.Add(
                new Node
                {
                    GraphId = 1,
                    Id = index + 1,
                    OffsetClock = origin.AddTicks(index * 10),
                });
        }

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        var graph = context
            .Graph<ClockGraph>()
            .InGraph(1);

        using var process = await graph
            .OrderedIndex<DateTimeOffset>("offset-process")
            .RefreshAsync(cancellationToken);

        using var native = await graph
            .OrderedIndex<DateTimeOffset>("offset-database")
            .RefreshAsync(cancellationToken);

        var boundary = origin.AddTicks(1);

        // Act
        var processLower = await process.LowerBoundAsync(boundary, cancellationToken);
        var nativeLower = await native.LowerBoundAsync(boundary, cancellationToken);
        var processUpper = await process.UpperBoundAsync(boundary, cancellationToken);
        var nativeUpper = await native.UpperBoundAsync(boundary, cancellationToken);

        // Assert
        Assert.Equal(nativeLower?.Reference.Key, processLower?.Reference.Key);
        Assert.Equal(nativeUpper?.Reference.Key, processUpper?.Reference.Key);
    }

    /// <summary>Rejects offsets that the actual selected PostgreSQL timestamp parameter codec cannot write.</summary>

    // WHY: A non-PostgreSQL target selection intentionally supplies no cases to this native-only qualification.
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Cases))]
    public async Task LowerBoundAsync_NonzeroOffsets_AreRejectedConsistently(
        string target,
        bool beforeEpoch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var context = database.CreateContext<ClockContext>(options => new ClockContext(options));
        await context.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        context.Add(new Instance { Id = 1 });
        context.Add(
            new Node
            {
                GraphId = 1,
                Id = 1,
                OffsetClock = DateTimeOffset.UnixEpoch,
            });

        await context.SaveChangesAsync(cancellationToken);
        var graph = context
            .Graph<ClockGraph>()
            .InGraph(1);

        using var process = await graph
            .OrderedIndex<DateTimeOffset>("offset-process")
            .RefreshAsync(cancellationToken);

        using var native = await graph
            .OrderedIndex<DateTimeOffset>("offset-database")
            .RefreshAsync(cancellationToken);

        var boundary = new DateTimeOffset(
            beforeEpoch
                ? 1999
                : 2026,
            1,
            1,
            12,
            0,
            0,
            TimeSpan.FromHours(1));

        // Act
        var processFailure = await Record.ExceptionAsync(async () =>
            await process.LowerBoundAsync(boundary, cancellationToken));

        var nativeFailure = await Record.ExceptionAsync(async () =>
            await native.LowerBoundAsync(boundary, cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(processFailure)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(nativeFailure)
                .Reason);
    }

    /// <summary>Binds complete native graph and node keys.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ClockGraph : GraphAccess<int, long>;

    /// <summary>Uses PostgreSQL UTC timestamps with explicit microsecond precision.</summary>
    public sealed class ClockContext : DbContext
    {
        /// <summary>Uses the provider fixture's real connection and graph registration.</summary>
        public ClockContext(
            DbContextOptions<ClockContext> options
        ) : base(options) { }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder
                .Entity<Instance>()
                .HasKey(row => row.Id);

            modelBuilder
                .Entity<Node>()
                .HasKey(row => new
                {
                    row.GraphId,
                    row.Id,
                });

            modelBuilder
                .Entity<Node>()
                .Property(row => row.Clock)
                .HasColumnType("timestamp(6) with time zone")
                .HasPrecision(6);

            modelBuilder
                .Entity<Node>()
                .Property(row => row.OffsetClock)
                .HasColumnType("timestamp(6) with time zone")
                .HasPrecision(6);

            modelBuilder
                .Entity<Node>()
                .Property(row => row.Time)
                .HasColumnType("time(6) without time zone");

            modelBuilder
                .Entity<Node>()
                .Property(row => row.Duration)
                .HasColumnType("interval");

            modelBuilder.HasGraph<ClockGraph>(graph =>
            {
                graph.IsDirected();
                graph.Instances<Instance>(source => source.HasGraphKey(row => row.Id));
                graph.Nodes<Node>(source =>
                {
                    source
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id);

                    source.HasOrderedIndex<DateTime>(
                        "clock-process",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Process)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Clock));

                    source.HasOrderedIndex<DateTime>(
                        "clock-database",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Clock));

                    source.HasOrderedIndex<DateTimeOffset>(
                        "offset-process",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Process)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.OffsetClock));

                    source.HasOrderedIndex<DateTimeOffset>(
                        "offset-database",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.OffsetClock));

                    source.HasOrderedIndex<TimeOnly>(
                        "time-process",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Process)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Time));

                    source.HasOrderedIndex<TimeOnly>(
                        "time-database",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Time));

                    source.HasOrderedIndex<TimeSpan>(
                        "duration-process",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Process)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Duration));

                    source.HasOrderedIndex<TimeSpan>(
                        "duration-database",
                        index => index
                            .UseStorage(GraphNodeIndexStorage.Database)
                            .WithVisibility(GraphNodeIndexVisibility.Fixed)
                            .Key(row => row.Duration));
                });
            });
        }
    }

    /// <summary>Provides one actual graph instance.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Instance
    {
        /// <summary>Gets or sets its complete graph key.</summary>
        public int Id { get; set; }
    }

    /// <summary>Provides finite stored instants independent of caller boundary precision.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class Node
    {
        /// <summary>Gets or sets the graph key.</summary>
        public int GraphId { get; set; }

        /// <summary>Gets or sets the node key.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the exact stored clock value.</summary>
        public DateTime Clock { get; set; }

        /// <summary>Gets or sets the explicitly UTC stored offset clock.</summary>
        public DateTimeOffset OffsetClock { get; set; }

        /// <summary>Gets or sets the native time-of-day value.</summary>
        public TimeOnly Time { get; set; }

        /// <summary>Gets or sets the signed native interval value.</summary>
        public TimeSpan Duration { get; set; }
    }
}
