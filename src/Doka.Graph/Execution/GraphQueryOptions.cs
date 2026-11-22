namespace Doka.Graph;

/// <summary>Declares independently optional resource limits for one graph query.</summary>
/// <remarks>
/// An explicit call value replaces its host default, while a host hard limit still applies.
/// Missing values impose no invented numeric default. These limits bound execution, not the
/// admissible paths, database physical work, bytes or total process memory.
/// </remarks>
[PublicAPI]
public sealed record GraphQueryOptions
{
    private static readonly GraphQueryOptions s_unlimited = new();

    /// <summary>Gets the elapsed execution limit, including pauses in an open result enumeration.</summary>
    /// <remarks>Timing begins at actual execution or first stream demand, not query construction.</remarks>
    public TimeSpan? MaxElapsedTime { get; init; }

    /// <summary>Gets the maximum cumulative concrete edge-transition examinations.</summary>
    /// <remarks>Repeated or rejected examinations count; merely reading a projection does not.</remarks>
    public long? MaxExaminedTransitions { get; init; }

    /// <summary>Gets the maximum simultaneously retained graph-owned search and helper records.</summary>
    /// <remarks>Separate copies count; aliases do not. This is not a byte or process-memory limit.</remarks>
    public long? MaxRetainedSearchStates { get; init; }

    /// <summary>Gets qualified internal strategy choices without adding public consumer configuration.</summary>
    internal GraphAlgorithmOptions? Algorithms { get; init; }

    /// <summary>Resolves validated call/default values under independently effective host hard limits.</summary>
    internal static GraphQueryOptions Resolve(
        GraphQueryOptions? call = null,
        GraphQueryOptions? defaults = null,
        GraphQueryOptions? hardLimits = null
    )
    {
        call?.Validate();
        defaults?.Validate();
        hardLimits?.Validate();

        var elapsed = Bound(call?.MaxElapsedTime ?? defaults?.MaxElapsedTime, hardLimits?.MaxElapsedTime);
        var transitions = Bound(
            call?.MaxExaminedTransitions ?? defaults?.MaxExaminedTransitions,
            hardLimits?.MaxExaminedTransitions);

        var retained = Bound(
            call?.MaxRetainedSearchStates ?? defaults?.MaxRetainedSearchStates,
            hardLimits?.MaxRetainedSearchStates);

        var algorithms = call?.Algorithms ?? defaults?.Algorithms;

        if (algorithms is null
            && elapsed is null
            && transitions is null
            && retained is null)
        {
            return s_unlimited;
        }

        return new GraphQueryOptions
        {
            Algorithms = algorithms,
            MaxElapsedTime = elapsed,
            MaxExaminedTransitions = transitions,
            MaxRetainedSearchStates = retained,
        };
    }

    /// <summary>Rejects invalid configuration before any query work or time accounting begins.</summary>
    internal void Validate()
    {
        if (Algorithms?.PrefetchSourceCount is < 0 or > 128)
        {
            throw new ArgumentOutOfRangeException(
                nameof(Algorithms),
                "An internal prefetch source bound must be between zero and 128.");
        }

        if (MaxElapsedTime is { } elapsed
            && elapsed < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxElapsedTime), "An elapsed limit cannot be negative.");
        }

        if (MaxExaminedTransitions is < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaxExaminedTransitions),
                "A transition limit cannot be negative.");
        }

        if (MaxRetainedSearchStates is < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaxRetainedSearchStates),
                "A retained-record limit cannot be negative.");
        }
    }

    /// <summary>Keeps the same optional hard-cap rule for time and cardinal dimensions.</summary>
    private static T? Bound<T>(
        T? requested,
        T? hardLimit
    )
        where T : struct, IComparable<T> => (requested, hardLimit) switch
    {
        (null, _) => hardLimit,
        (_, null) => requested,
        ({ } value, { } ceiling) => value.CompareTo(ceiling) <= 0
            ? value
            : ceiling,
    };
}
