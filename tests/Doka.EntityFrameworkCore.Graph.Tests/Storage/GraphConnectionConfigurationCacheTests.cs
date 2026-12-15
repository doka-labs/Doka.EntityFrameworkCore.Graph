namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks configured-route memoization without timing or allocation thresholds.</summary>
public sealed class GraphConnectionConfigurationCacheTests
{
    /// <summary>Parses the same immutable object once without caching its credential-bearing input.</summary>
    [Fact]
    public void Get_RepeatedConfigurationIdentity_ReusesOneProjection()
    {
        // Arrange
        using var connection = new SqliteConnection();
        var calls = 0;
        var cache = new GraphConnectionConfigurationCache<Projection>(text => new Projection(++calls, text.Length));
        var configuration = FreshConfiguration();
        var first = cache.Get(connection, configuration);

        // Act
        var second = cache.Get(connection, configuration);

        // Assert
        Assert.Same(first, second);
        Assert.Equal(configuration.Length, second.Length);
        Assert.Equal(1, calls);
    }

    /// <summary>Preserves configuration-object identity even when replacement text is equal.</summary>
    [Fact]
    public void Get_EqualContentReplacementConfiguration_IsParsedAgain()
    {
        // Arrange
        using var connection = new SqliteConnection();
        var calls = 0;
        var cache = new GraphConnectionConfigurationCache<Projection>(text => new Projection(++calls, text.Length));
        var initial = FreshConfiguration();
        var replacement = FreshConfiguration();
        var first = cache.Get(connection, initial);

        // Act
        var second = cache.Get(connection, replacement);

        // Assert
        Assert.Equal(initial, replacement);
        Assert.NotSame(initial, replacement);
        Assert.NotSame(first, second);
        Assert.Equal(2, calls);
    }

    /// <summary>Does not share a projection across independent native connection identities.</summary>
    [Fact]
    public void Get_IndependentConnections_DoNotShareAProjection()
    {
        // Arrange
        using var firstConnection = new SqliteConnection();
        using var secondConnection = new SqliteConnection();
        var calls = 0;
        var cache = new GraphConnectionConfigurationCache<Projection>(text => new Projection(++calls, text.Length));
        var configuration = FreshConfiguration();
        var first = cache.Get(firstConnection, configuration);

        // Act
        var second = cache.Get(secondConnection, configuration);

        // Assert
        Assert.NotSame(first, second);
        Assert.Equal(2, calls);
    }

    /// <summary>A failed replacement never returns the earlier route or publishes a successful cache hit.</summary>
    [Fact]
    public void Get_RejectedConfiguration_IsNotReplacedWithCachedSuccess()
    {
        // Arrange
        using var connection = new SqliteConnection();
        var calls = 0;
        var rejected = FreshConfiguration();
        var expected = new InvalidOperationException("Rejected configured route.");
        var cache = new GraphConnectionConfigurationCache<Projection>(text =>
        {
            calls++;

            return ReferenceEquals(text, rejected)
                ? throw expected
                : new Projection(calls, text.Length);
        });

        var first = cache.Get(connection, FreshConfiguration());
        var failures = new Exception?[2];

        // Act
        for (var index = 0; index < failures.Length; index++)
        {
            // WHY: Record.Exception invokes this callback synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            failures[index] = Record.Exception(() => cache.Get(connection, rejected));
        }

        // Assert
        Assert.All(failures, failure => Assert.Same(expected, failure));
        Assert.Equal(1, first.Ordinal);
        Assert.Equal(3, calls);
    }

    /// <summary>Concurrent first captures publish one projection for the same immutable source.</summary>
    [Fact]
    public async Task Run_ConcurrentConfiguration_CaptureParsesOnce()
    {
        // Arrange
        await using var connection = new SqliteConnection();
        var calls = 0;
        var cache = new GraphConnectionConfigurationCache<Projection>(text => new Projection(
            Interlocked.Increment(ref calls),
            text.Length));

        var configuration = FreshConfiguration();
        var captures = new Task<Projection>[16];

        // Act
        for (var index = 0; index < captures.Length; index++)
        {
            // WHY: Task.WhenAll joins every cache callback, including failures, before the connection is disposed.
            // ReSharper disable once AccessToDisposedClosure
            captures[index] = Task.Run(() => cache.Get(connection, configuration));
        }

        var projections = await Task.WhenAll(captures);

        // Assert
        Assert.All(projections, projection => Assert.Same(projections[0], projection));
        Assert.Equal(1, calls);
    }

    /// <summary>The cache does not extend the lifetime of its native connection key.</summary>
    [Fact]
    public void CollectUnreachable_ConnectionKeys_AreWeaklyHeld()
    {
        // Arrange
        var cache = new GraphConnectionConfigurationCache<int>(static text => text.Length);
        var connection = CaptureTransientConnection(cache);

        // Act
        CollectUnreachable();

        // Assert
        Assert.False(IsAlive(connection));
        GC.KeepAlive(cache);
    }

    /// <summary>The cached safe projection does not extend the lifetime of the configured string.</summary>
    [Fact]
    public void CollectUnreachable_ConfigurationKeys_AreWeaklyHeld()
    {
        // Arrange
        using var connection = new SqliteConnection();
        var cache = new GraphConnectionConfigurationCache<int>(static text => text.Length);
        var configuration = CaptureTransientConfiguration(cache, connection);

        // Act
        CollectUnreachable();

        // Assert
        Assert.False(IsAlive(configuration));
        GC.KeepAlive(cache);
        GC.KeepAlive(connection);
    }

    private static string FreshConfiguration() => new("route=one;credential=fixture".AsSpan());

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<SqliteConnection> CaptureTransientConnection(
        GraphConnectionConfigurationCache<int> cache
    )
    {
        using var connection = new SqliteConnection();
        _ = cache.Get(connection, FreshConfiguration());

        return new WeakReference<SqliteConnection>(connection);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<string> CaptureTransientConfiguration(
        GraphConnectionConfigurationCache<int> cache,
        DbConnection connection
    )
    {
        var configuration = FreshConfiguration();
        _ = cache.Get(connection, configuration);

        return new WeakReference<string>(configuration);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsAlive<T>(
        WeakReference<T> reference
    )
        where T : class => reference.TryGetTarget(out _);

    private static void CollectUnreachable()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private sealed record Projection(
        int Ordinal,
        int Length
    );
}
