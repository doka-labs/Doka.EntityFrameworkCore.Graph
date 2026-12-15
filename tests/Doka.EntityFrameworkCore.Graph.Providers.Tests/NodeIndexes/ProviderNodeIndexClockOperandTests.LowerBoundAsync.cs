namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderNodeIndexClockOperandTests
{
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

        AddFineUtcNodes(context, origin, beforeEpoch);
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
        var processFailure =
            await Record.ExceptionAsync(async () => await process.LowerBoundAsync(boundary, cancellationToken));

        var nativeFailure =
            await Record.ExceptionAsync(async () => await native.LowerBoundAsync(boundary, cancellationToken));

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

    /// <summary>Adds three nodes whose clock, time and duration values step by exact microseconds.</summary>
    private static void AddFineUtcNodes(
        ClockContext context,
        DateTime origin,
        bool beforeEpoch
    )
    {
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
    }
}
