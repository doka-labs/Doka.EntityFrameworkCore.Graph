namespace Doka.Graph.Testing;

/// <summary>Reads explicit test limits without imposing a machine-dependent completion deadline.</summary>
internal static class GraphTestExecutionPolicy
{
    internal const string CommandTimeoutVariable = "DOKA_GRAPH_TEST_COMMAND_TIMEOUT_SECONDS";
    internal const string WatchdogTimeoutVariable = "DOKA_GRAPH_TEST_WATCHDOG_TIMEOUT_SECONDS";

    // WHY: System.Threading.CancellationTokenSource uses the runtime timer's UInt32 millisecond range.
    private const int MaximumWatchdogSeconds = 4_294_967;

    /// <summary>Gets zero for unlimited ordinary commands unless the operator explicitly supplies a limit.</summary>
    internal static int CommandTimeoutSeconds => ParseSeconds(
        Environment.GetEnvironmentVariable(CommandTimeoutVariable),
        CommandTimeoutVariable);

    /// <summary>Gets an explicitly configured readiness window, or unlimited waiting with caller
    /// cancellation.</summary>
    internal static TimeSpan ContainerWaitTimeout
    {
        get
        {
            var seconds = ParseWatchdogSeconds(Environment.GetEnvironmentVariable(WatchdogTimeoutVariable));

            return seconds == 0
                ? Timeout.InfiniteTimeSpan
                : TimeSpan.FromSeconds(seconds);
        }
    }

    /// <summary>Links caller cancellation and adds a watchdog only when explicitly configured.</summary>
    internal static CancellationTokenSource CreateWatchdog(
        CancellationToken parentCancellationToken
    ) => CreateWatchdog(
        ParseWatchdogSeconds(
            Environment.GetEnvironmentVariable(WatchdogTimeoutVariable)),
        parentCancellationToken);

    /// <summary>Keeps test recovery independent of an already canceled forward operation.</summary>
    internal static CancellationTokenSource CreateCleanupWatchdog() => CreateWatchdog(CancellationToken.None);

    /// <summary>Parses a nonnegative, invariant second count; missing or empty configuration means unlimited.</summary>
    internal static int ParseSeconds(
        string? value,
        string variable
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return 0;
        }

        if (!int.TryParse(
            value.Trim(),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var seconds))
        {
            throw new ArgumentException(
                "The " + variable + " test setting must contain nonnegative whole seconds.",
                nameof(value));
        }

        return seconds;
    }

    /// <summary>Validates the runtime timer range before constructing an optional watchdog.</summary>
    internal static int ParseWatchdogSeconds(
        string? value
    )
    {
        var seconds = ParseSeconds(value, WatchdogTimeoutVariable);

        if (seconds > MaximumWatchdogSeconds)
        {
            throw new ArgumentException(
                "The " + WatchdogTimeoutVariable + " test watchdog exceeds the runtime timer range.",
                nameof(value));
        }

        return seconds;
    }

    /// <summary>Constructs the same cancellation owner from a previously validated, explicit configuration.</summary>
    internal static CancellationTokenSource CreateWatchdog(
        int seconds,
        CancellationToken parentCancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(seconds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(seconds, MaximumWatchdogSeconds);
        var source = parentCancellationToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(parentCancellationToken)
            : new CancellationTokenSource();

        // WHY: A slow but correct database operation must not fail against an implicit fixture stopwatch.
        // An operator can still opt into a bounded diagnostic run and can always cancel the caller.
        if (seconds != 0)
        {
            source.CancelAfter(TimeSpan.FromSeconds(seconds));
        }

        return source;
    }
}
