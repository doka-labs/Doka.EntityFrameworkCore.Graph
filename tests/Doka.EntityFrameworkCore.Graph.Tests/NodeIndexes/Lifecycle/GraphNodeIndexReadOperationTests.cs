namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Verifies index read ownership, exception identities and cancellation-independent cleanup.</summary>
public sealed partial class GraphNodeIndexReadOperationTests
{
    private static readonly string[] s_openAndSession = ["open", "session"];
    private static readonly string[] s_completeCleanup = ["open", "cursor", "session"];
    private static readonly int[] s_singleValue = [7];

    /// <summary>Retains both exception objects when terminal execution and native cleanup fail.</summary>
    [Fact]
    public async Task RunAsync_TerminalFailure_PreservesPrimaryAndCleanupIdentity()
    {
        // Arrange
        using var probe = new Probe(TestContext.Current.CancellationToken);
        var primary = new IOException("execution");
        var cleanup = new IOException("session");
        probe.Session.DisposeFailure = cleanup;

        // Act
        var error = await Record.ExceptionAsync(() => GraphNodeIndexReadOperation.RunAsync(
            probe.Binding,
            probe.Platform,
            probe.Execution,
            (_, _) => ValueTask.FromException<int>(primary),
            TestContext.Current.CancellationToken));

        // Assert
        var aggregate = Assert.IsType<AggregateException>(error);
        Assert.Same(primary, aggregate.InnerExceptions[0]);
        Assert.Same(cleanup, aggregate.InnerExceptions[1]);
        Assert.Equal(s_openAndSession, probe.Trace);
    }

    /// <summary>A successful terminal preserves an explicitly null result.</summary>
    [Fact]
    public async Task RunAsync_TerminalNullResult_DoesNotBecomeMissing()
    {
        // Arrange
        using var probe = new Probe(TestContext.Current.CancellationToken);

        // Act
        var result = await GraphNodeIndexReadOperation.RunAsync<string?>(
            probe.Binding,
            probe.Platform,
            probe.Execution,
            static (_, _) => ValueTask.FromResult<string?>(null),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(result);
        Assert.Equal(s_openAndSession, probe.Trace);
    }

    /// <summary>A cleanup-only failure remains the original exception instead of becoming a successful value.</summary>
    [Fact]
    public async Task RunAsync_SuccessfulTerminal_StillReportsCleanupFailure()
    {
        // Arrange
        using var probe = new Probe(TestContext.Current.CancellationToken);
        var cleanup = new IOException("session");
        probe.Session.DisposeFailure = cleanup;

        // Act
        var error = await Record.ExceptionAsync(() => GraphNodeIndexReadOperation.RunAsync(
            probe.Binding,
            probe.Platform,
            probe.Execution,
            static (_, _) => ValueTask.FromResult(17),
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(cleanup, error);
        Assert.Equal(s_openAndSession, probe.Trace);
    }

    /// <summary>Complete enumeration publishes its value and disposes both owners exactly once.</summary>
    [Fact]
    public async Task Read_ExhaustedStream_ReleasesBothOwners()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var probe = new Probe(cancellationToken);
        var values = new List<int>();

        // Act
        await foreach (var value in probe
            .Read(cancellationToken)

            // WHY: Factory and enumeration share the same token; retain the explicit demand-cancellation contract.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken))
        {
            values.Add(value);
        }

        // Assert
        Assert.Equal(s_singleValue, values);
        Assert.Equal(s_completeCleanup, probe.Trace);
    }

    /// <summary>Cursor and session cleanup preserve the original failure and reverse ownership order.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MoveNextAsync_StreamFailure_PreservesNestedCleanupIdentity(
        bool currentFails
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var probe = new Probe(cancellationToken);
        var primary = new IOException("read");
        var cursorCleanup = new IOException("cursor cleanup");
        var sessionCleanup = new IOException("session cleanup");
        probe.Cursor.MoveFailure = currentFails
            ? null
            : primary;

        probe.Cursor.CurrentFailure = currentFails
            ? primary
            : null;

        probe.Cursor.DisposeFailure = cursorCleanup;
        probe.Session.DisposeFailure = sessionCleanup;
        await using var reader = probe
            .Read(cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(async () => await reader.MoveNextAsync());

        // Assert
        var outer = Assert.IsType<AggregateException>(error);
        var inner = Assert.IsType<AggregateException>(outer.InnerExceptions[0]);
        Assert.Same(primary, inner.InnerExceptions[0]);
        Assert.Same(cursorCleanup, inner.InnerExceptions[1]);
        Assert.Same(sessionCleanup, outer.InnerExceptions[1]);
        Assert.Equal(s_completeCleanup, probe.Trace);
    }

    /// <summary>Early consumer disposal closes the native cursor before its session, even after cancellation.</summary>
    [Fact]
    public async Task MoveNextAsync_Early_DisposeAfterCancellationStillCleansBothOwners()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        using var probe = new Probe(cancellation.Token);
        var reader = probe
            .Read(cancellation.Token)
            .GetAsyncEnumerator(cancellation.Token);

        // Act
        var moved = await reader.MoveNextAsync();

        // WHY: Keep the controlled cancellation point synchronous before observing or releasing the paused read and
        // its ownership state.
        // ReSharper disable once MethodHasAsyncOverload
        cancellation.Cancel();
        await reader.DisposeAsync();

        // Assert
        Assert.True(moved);
        Assert.Equal(s_completeCleanup, probe.Trace);
        Assert.True(probe.Cursor.CancellationObservedDuringCleanup);
        Assert.True(probe.Session.CancellationObservedDuringCleanup);
        Assert.Equal(cancellation.Token, probe.Cursor.EnumerationToken);
    }

    /// <summary>Reader construction failure still cleans the already acquired session.</summary>
    [Fact]
    public async Task MoveNextAsync_EnumeratorConstructionFailure_StillCleansSession()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var probe = new Probe(cancellationToken);
        var primary = new IOException("enumerator");
        probe.Cursor.EnumerationFailure = primary;
        await using var reader = probe
            .Read(cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () => await reader.MoveNextAsync());

        // Assert
        Assert.Same(primary, failure);
        Assert.Equal(s_openAndSession, probe.Trace);
    }

    /// <summary>A never-started stream acquires no session and a canceled first demand cannot open one.</summary>
    [Fact]
    public async Task DisposeAsync_DeferredAndAlreadyCancelledStreams_NeverOpenSession()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        using var probe = new Probe(cancellation.Token);
        var neverStarted = probe
            .Read(cancellation.Token)
            .GetAsyncEnumerator(cancellation.Token);

        var cancelled = probe
            .Read(cancellation.Token)
            .GetAsyncEnumerator(cancellation.Token);

        // Act
        await neverStarted.DisposeAsync();
        await cancellation.CancelAsync();
        var failure = await Record.ExceptionAsync(async () => await cancelled.MoveNextAsync());
        await cancelled.DisposeAsync();

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Empty(probe.Trace);
    }
}
