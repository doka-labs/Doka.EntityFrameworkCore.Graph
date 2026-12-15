namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Compares public process and native boundaries against actual DATETIME(6) parameter transport.</summary>
public sealed class GraphNodeIndexClockOperandTests
{
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Reuses the owned native engine and its independently isolated databases.</summary>
    public GraphNodeIndexClockOperandTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Includes UTC dates on both sides of PostgreSQL's epoch for provider comparison.</summary>
    public static TheoryData<string, bool> Cases
    {
        get
        {
            var result = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected engine catalog while qualifying both timestamp origin sides.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                result.Add(targets[index].Alias, false);
                result.Add(targets[index].Alias, true);
            }

            return result;
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Accepts ordinary fine UTC ticks while keeping both storage forms' boundary semantics equal.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task LowerBoundAsync_FineUtcBoundaries_MatchNativeParameterTransport(
        string target,
        bool beforeEpoch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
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

        AddClockNodes(context, origin, beforeEpoch);

        await context.SaveGraphHostChangesAsync(context.SaveChangesAsync, cancellationToken);

        context.ChangeTracker.Clear();
        var stored = await context
            .Set<NativeNode>()
            .OrderBy(row => row.Id)
            .Select(row => EF.Property<DateTime>(row, "SortClock"))
            .ToArrayAsync(cancellationToken);

        var graph = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7);

        using var process = await graph
            .OrderedIndex<DateTime>("clock-process")
            .RefreshAsync(cancellationToken);

        using var native = await graph
            .OrderedIndex<DateTime>("clock-database")
            .RefreshAsync(cancellationToken);

        using var convertedProcess = await graph
            .OrderedIndex<long>("converted-process")
            .RefreshAsync(cancellationToken);

        using var convertedNative = await graph
            .OrderedIndex<long>("converted-database")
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

        var convertedProcessLower = await convertedProcess.LowerBoundAsync(boundary.Ticks, cancellationToken);
        var convertedNativeLower = await convertedNative.LowerBoundAsync(boundary.Ticks, cancellationToken);
        var convertedProcessUpper = await convertedProcess.UpperBoundAsync(boundary.Ticks, cancellationToken);
        var convertedNativeUpper = await convertedNative.UpperBoundAsync(boundary.Ticks, cancellationToken);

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
        Assert.Equal(convertedNativeLower?.Reference.Key, convertedProcessLower?.Reference.Key);
        Assert.Equal(convertedNativeUpper?.Reference.Key, convertedProcessUpper?.Reference.Key);
    }

    private static void AddClockNodes(
        NativeContext context,
        DateTime origin,
        bool beforeEpoch
    )
    {
        context.Add(new NativeGraphInstance { Id = 7 });

        // WHY: All stored points are exact microseconds; only the caller-supplied boundary has finer precision.
        for (var index = 0; index < 3; index++)
        {
            var node = new NativeNode
            {
                StorageId = index + 1,
                GraphId = 7,
                Id = index + 1,
                Enabled = true,
            };

            context.Add(node);
            context
                .Entry(node)
                .Property<DateTime>("SortClock")
                .CurrentValue = origin.AddTicks(index * 10);

            context
                .Entry(node)
                .Property<long>("ConvertedClock")
                .CurrentValue = origin.AddTicks(index * 10)
                .Ticks;

            context
                .Entry(node)
                .Property<TimeOnly>("Time")
                .CurrentValue = new TimeOnly(12, 0).Add(TimeSpan.FromTicks(index * 10));

            context
                .Entry(node)
                .Property<TimeSpan>("Duration")
                .CurrentValue = TimeSpan
                .FromSeconds(
                    beforeEpoch
                        ? -1
                        : 1)
                .Add(TimeSpan.FromTicks(index * 10));
        }
    }

    private static void Configure(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model
            .Entity<NativeNode>()
            .Property<DateTime>("SortClock")
            .HasColumnType("datetime(6)")
            .HasPrecision(6);

        model
            .Entity<NativeNode>()
            .Property<long>("ConvertedClock")
            .HasConversion(value => new DateTime(value, DateTimeKind.Utc), value => value.Ticks)
            .HasColumnType("datetime(6)")
            .HasPrecision(6);

        model
            .Entity<NativeNode>()
            .Property<TimeOnly>("Time")
            .HasColumnType("time(6)");

        model
            .Entity<NativeNode>()
            .Property<TimeSpan>("Duration")
            .HasColumnType("time(6)");

        model.HasGraph<NativeDirectedGraph>(graph => graph.Nodes<NativeNode>(source =>
        {
            source.HasOrderedIndex<DateTime>(
                "clock-process",
                index => index
                    .UseStorage(GraphNodeIndexStorage.Process)
                    .WithVisibility(GraphNodeIndexVisibility.Fixed)
                    .Key(row => EF.Property<DateTime>(row, "SortClock")));

            source.HasOrderedIndex<DateTime>(
                "clock-database",
                index => index
                    .UseStorage(GraphNodeIndexStorage.Database)
                    .WithVisibility(GraphNodeIndexVisibility.Fixed)
                    .Key(row => EF.Property<DateTime>(row, "SortClock")));

            source.HasOrderedIndex<long>(
                "converted-process",
                index => index
                    .UseStorage(GraphNodeIndexStorage.Process)
                    .WithVisibility(GraphNodeIndexVisibility.Fixed)
                    .Key(row => EF.Property<long>(row, "ConvertedClock")));

            source.HasOrderedIndex<long>(
                "converted-database",
                index => index
                    .UseStorage(GraphNodeIndexStorage.Database)
                    .WithVisibility(GraphNodeIndexVisibility.Fixed)
                    .Key(row => EF.Property<long>(row, "ConvertedClock")));

            source.HasOrderedIndex<TimeOnly>(
                "time-process",
                index => index
                    .UseStorage(GraphNodeIndexStorage.Process)
                    .WithVisibility(GraphNodeIndexVisibility.Fixed)
                    .Key(row => EF.Property<TimeOnly>(row, "Time")));

            source.HasOrderedIndex<TimeOnly>(
                "time-database",
                index => index
                    .UseStorage(GraphNodeIndexStorage.Database)
                    .WithVisibility(GraphNodeIndexVisibility.Fixed)
                    .Key(row => EF.Property<TimeOnly>(row, "Time")));

            source.HasOrderedIndex<TimeSpan>(
                "duration-process",
                index => index
                    .UseStorage(GraphNodeIndexStorage.Process)
                    .WithVisibility(GraphNodeIndexVisibility.Fixed)
                    .Key(row => EF.Property<TimeSpan>(row, "Duration")));

            source.HasOrderedIndex<TimeSpan>(
                "duration-database",
                index => index
                    .UseStorage(GraphNodeIndexStorage.Database)
                    .WithVisibility(GraphNodeIndexVisibility.Fixed)
                    .Key(row => EF.Property<TimeSpan>(row, "Duration")));
        }));
    }
}
