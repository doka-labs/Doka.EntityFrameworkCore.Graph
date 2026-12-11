namespace Doka.Graph.Tests;

public sealed class GraphSynchronousDisposalTests
{
    [Fact]
    public async Task Dispose_DurationProfileCursor_RejectsLaterReadsAndRepeatedRelease()
    {
        // Arrange
        var execution = Execution();
        var profile = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(4)), TimeSpan.FromTicks(1)),
        ]);

        var cursor = await new GraphDurationProfileSource(profile).OpenAsync(
            new GraphTickRange(0, 4),
            execution,
            TestContext.Current.CancellationToken);

        // Act
        var disposable = Assert.IsAssignableFrom<IDisposable>(cursor);
        disposable.Dispose();
        disposable.Dispose();
        await cursor.DisposeAsync();

        var failure = await Record.ExceptionAsync(async () =>
            await cursor.ReadAsync(1, TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<ObjectDisposedException>(failure);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_UndisposedDurationProfileCursor_ReturnsTheProfile()
    {
        // Arrange
        var execution = Execution();
        var profile = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(4)), TimeSpan.FromTicks(1)),
        ]);

        var cursor = await new GraphDurationProfileSource(profile).OpenAsync(
            new GraphTickRange(0, 4),
            execution,
            TestContext.Current.CancellationToken);

        // Act
        using var batch = await cursor.ReadAsync(1, TestContext.Current.CancellationToken);
        ((IDisposable)cursor).Dispose();

        // Assert
        Assert.NotNull(batch);
    }

    [Fact]
    public async Task Dispose_WindowSetAvailabilityCursor_RejectsLaterReadsAndRepeatedRelease()
    {
        // Arrange
        var execution = Execution();
        var source = new GraphWindowSetAvailabilitySource(
            GraphWindowSet.Create([new GraphTimeWindow(Utc(0), Utc(4))]));

        var cursor = await source.OpenAsync(
            new GraphTickRange(0, 4),
            execution,
            TestContext.Current.CancellationToken);

        // Act
        var disposable = Assert.IsAssignableFrom<IDisposable>(cursor);
        disposable.Dispose();
        disposable.Dispose();
        await cursor.DisposeAsync();

        var failure = await Record.ExceptionAsync(async () =>
            await cursor.ReadAsync(1, TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<ObjectDisposedException>(failure);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_UndisposedWindowSetAvailabilityCursor_ReturnsTheWindow()
    {
        // Arrange
        var execution = Execution();
        var source = new GraphWindowSetAvailabilitySource(
            GraphWindowSet.Create([new GraphTimeWindow(Utc(0), Utc(4))]));

        var cursor = await source.OpenAsync(
            new GraphTickRange(0, 4),
            execution,
            TestContext.Current.CancellationToken);

        // Act
        using var batch = await cursor.ReadAsync(1, TestContext.Current.CancellationToken);
        ((IDisposable)cursor).Dispose();

        // Assert
        Assert.NotNull(batch);
        Assert.Equal(1, batch.Count);
    }

    [Fact]
    public async Task Dispose_WindowSetExceptionCursor_RejectsLaterReadsAndRepeatedRelease()
    {
        // Arrange
        var execution = Execution();
        var source = new GraphWindowSetExceptionSource(
            GraphWindowSet.Create([new GraphTimeWindow(Utc(0), Utc(4))]));

        var cursor = await source.OpenAsync(
            new GraphTickRange(0, 4),
            execution,
            TestContext.Current.CancellationToken);

        // Act
        var disposable = Assert.IsAssignableFrom<IDisposable>(cursor);
        disposable.Dispose();
        disposable.Dispose();
        await cursor.DisposeAsync();

        var failure = await Record.ExceptionAsync(async () =>
            await cursor.ReadAsync(TestContext.Current.CancellationToken));

        // Assert
        Assert.IsType<ObjectDisposedException>(failure);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_UndisposedWindowSetExceptionCursor_ReturnsTheWindow()
    {
        // Arrange
        var execution = Execution();
        var source = new GraphWindowSetExceptionSource(
            GraphWindowSet.Create([new GraphTimeWindow(Utc(0), Utc(4))]));

        var cursor = await source.OpenAsync(
            new GraphTickRange(0, 4),
            execution,
            TestContext.Current.CancellationToken);

        // Act
        using var batch = await cursor.ReadAsync(TestContext.Current.CancellationToken);
        ((IDisposable)cursor).Dispose();

        // Assert
        Assert.NotNull(batch);
    }

    private static GraphExecutionScope Execution() => new(
        new GraphQueryOptions { MaxRetainedSearchStates = 64 },
        timeProvider: null,
        observations: null,
        cancellationToken: TestContext.Current.CancellationToken);

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);
}
