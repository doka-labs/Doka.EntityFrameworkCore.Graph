namespace Doka.Graph;

/// <summary>Owns input interpretation and the separately declared precision of stored graph time fields.</summary>
/// <remarks>
/// Bind a policy once to a temporal mapping. Query instants use <see cref="ToUtc(DateTime)" /> and keep
/// their original ticks; only stored fields use the normalization methods. A custom converter must
/// be pure and safe for every concurrent consumer that shares the policy. Raw values read from a
/// declared UTC store are reconstructed as UTC by the adapter, not interpreted again as local input.
/// </remarks>
public sealed class GraphTimePolicy
{
    private readonly Func<DateTime, DateTime>? _inputConverter;
    private readonly long _quantumTicks;

    /// <summary>Creates a reusable temporal mapping policy without introducing a per-query time service.</summary>
    /// <param name="precision">The precision of the declared stored time fields.</param>
    /// <param name="precisionLoss">Whether to floor finer stored values or explicitly reject them.</param>
    /// <param name="inputConverter">
    /// Optional interpretation of non-UTC DateTime input. It must return a UTC value. Without it,
    /// ToUniversalTime interprets Local and Unspecified values using the local computer time zone.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">A precision or precision-loss mode is unknown.</exception>
    public GraphTimePolicy(
        GraphTimePrecision precision = GraphTimePrecision.Ticks,
        GraphTimePrecisionLoss precisionLoss = GraphTimePrecisionLoss.Floor,
        Func<DateTime, DateTime>? inputConverter = null
    )
    {
        _quantumTicks = precision switch
        {
            GraphTimePrecision.Ticks => 1,
            GraphTimePrecision.Microseconds => TimeSpan.TicksPerMicrosecond,
            _ => throw new ArgumentOutOfRangeException(nameof(precision)),
        };

        if (precisionLoss is not (GraphTimePrecisionLoss.Floor or GraphTimePrecisionLoss.Reject))
        {
            throw new ArgumentOutOfRangeException(nameof(precisionLoss));
        }

        Precision = precision;
        PrecisionLoss = precisionLoss;
        _inputConverter = inputConverter;
    }

    /// <summary>Gets the shared policy that preserves all ticks and uses normal .NET UTC input conversion.</summary>
    public static GraphTimePolicy Ticks { get; } = new();

    /// <summary>Gets the shared policy that floors stored UTC fields to complete microseconds.</summary>
    public static GraphTimePolicy Microseconds { get; } = new(GraphTimePrecision.Microseconds);

    /// <summary>Gets the declared stored-field precision, which does not reduce query instants.</summary>
    public GraphTimePrecision Precision { get; }

    /// <summary>Gets the explicitly selected response to finer stored input values.</summary>
    public GraphTimePrecisionLoss PrecisionLoss { get; }

    /// <summary>Interprets an external DateTime as UTC while preserving every request tick.</summary>
    /// <param name="value">The external input; UTC values already identify their moment.</param>
    /// <returns>The UTC instant without reducing its precision.</returns>
    /// <exception cref="GraphTimeException">The configured converter did not return UTC.</exception>
    public DateTime ToUtc(
        DateTime value
    )
    {
        // WHY: UTC already identifies the moment. Reapplying an interpretation callback could shift
        // computed arrivals or values returned by the host's existing UTC converter a second time.
        if (value.Kind is DateTimeKind.Utc)
        {
            return value;
        }

        if (_inputConverter is null)
        {
            return value.ToUniversalTime();
        }

        var converted = _inputConverter(value);

        if (converted.Kind is not DateTimeKind.Utc)
        {
            throw new GraphTimeException(
                GraphTimeFailureReason.ConverterDidNotReturnUtc,
                "The graph input converter must return a UTC DateTime.",
                value,
                converted);
        }

        return converted;
    }

    /// <summary>Uses an offset input's definite UTC moment without reinterpreting it or reducing ticks.</summary>
    /// <param name="value">The offset-bearing external input.</param>
    /// <returns>The same instant represented as UTC DateTime.</returns>
    public static DateTime ToUtc(
        DateTimeOffset value
    ) => value.UtcDateTime;

    /// <summary>Converts and normalizes one declared stored time field.</summary>
    /// <param name="value">The stored-field input before UTC interpretation or precision reduction.</param>
    /// <returns>The canonical UTC value at the declared stored precision.</returns>
    /// <exception cref="GraphTimeException">Conversion or the explicitly selected precision rule failed.</exception>
    public DateTime NormalizeStored(
        DateTime value
    )
    {
        var utc = ToUtc(value);
        var normalized = ProjectPrecision(utc);

        if (PrecisionLoss is GraphTimePrecisionLoss.Reject
            && utc.Ticks != normalized.Ticks)
        {
            throw CreatePrecisionLoss(value, normalized);
        }

        return normalized;
    }

    /// <summary>Converts and validates one interval before it can contribute to availability.</summary>
    /// <param name="window">The raw half-open interval; either missing bound is explicitly unbounded.</param>
    /// <returns>A nonempty canonical UTC interval at the declared stored precision.</returns>
    /// <exception cref="GraphTimeException">
    /// Input bounds are reversed, initially empty, collapsed by normalization, or violate conversion/precision rules.
    /// </exception>
    public GraphTimeWindow NormalizeWindow(
        GraphTimeWindow window
    )
    {
        var utcStart = window.Start is { } startInput
            ? ToUtc(startInput)
            : (DateTime?)null;

        var utcEnd = window.End is { } endInput
            ? ToUtc(endInput)
            : (DateTime?)null;

        var converted = new GraphTimeWindow(utcStart, utcEnd);

        // WHY: Flooring can hide a reversed interval as equal boundaries. Order belongs to the
        // interpreted UTC input and must be checked before any precision is discarded.
        if (utcStart is { } start
            && utcEnd is { } end)
        {
            if (start > end)
            {
                throw new GraphTimeException(
                    GraphTimeFailureReason.ReversedWindow,
                    "The graph window start must precede its end.",
                    originalWindow: window,
                    effectiveWindow: converted);
            }

            if (start == end)
            {
                throw new GraphTimeException(
                    GraphTimeFailureReason.EmptyWindow,
                    "A graph availability window cannot be empty.",
                    originalWindow: window,
                    effectiveWindow: converted);
            }
        }

        var normalizedStart = utcStart is { } finiteStart
            ? ProjectPrecision(finiteStart)
            : (DateTime?)null;

        var normalizedEnd = utcEnd is { } finiteEnd
            ? ProjectPrecision(finiteEnd)
            : (DateTime?)null;

        var normalized = new GraphTimeWindow(normalizedStart, normalizedEnd);

        if (PrecisionLoss is GraphTimePrecisionLoss.Reject)
        {
            if ((window.Start, utcStart, normalizedStart) is ({ } originalStart, { } beforeStart, { } afterStart)
                && beforeStart != afterStart)
            {
                throw CreatePrecisionLoss(originalStart, afterStart, window, normalized);
            }

            if ((window.End, utcEnd, normalizedEnd) is ({ } originalEnd, { } beforeEnd, { } afterEnd)
                && beforeEnd != afterEnd)
            {
                throw CreatePrecisionLoss(originalEnd, afterEnd, window, normalized);
            }
        }

        if (normalizedStart is { } storedStart
            && normalizedEnd is { } storedEnd
            && storedStart == storedEnd)
        {
            throw new GraphTimeException(
                GraphTimeFailureReason.CollapsedWindow,
                "The graph window becomes empty at the declared stored precision.",
                originalWindow: window,
                effectiveWindow: normalized);
        }

        return normalized;
    }

    /// <summary>Projects an already interpreted UTC value without calling an input converter again.</summary>
    private DateTime ProjectPrecision(
        DateTime utc
    )
    {
        // WHY: Exact-tick mappings need no reduction; keep their common path free of a division.
        if (_quantumTicks == 1)
        {
            return utc;
        }

        var remainder = utc.Ticks % _quantumTicks;

        return remainder == 0
            ? utc
            : new DateTime(utc.Ticks - remainder, DateTimeKind.Utc);
    }

    /// <summary>Keeps scalar and window precision rejections on one classified error path.</summary>
    private static GraphTimeException CreatePrecisionLoss(
        DateTime originalValue,
        DateTime effectiveValue,
        GraphTimeWindow? originalWindow = null,
        GraphTimeWindow? effectiveWindow = null
    ) => new(
        GraphTimeFailureReason.PrecisionLoss,
        "The graph time value cannot be represented exactly at the declared stored precision.",
        originalValue,
        effectiveValue,
        originalWindow,
        effectiveWindow);
}
