namespace Doka.Graph;

/// <summary>Owns a validated immutable duration profile on the representable UTC departure axis.</summary>
/// <remarks>
/// Profile preparation validates raw functions before ceiling and retains no caller-owned buffer.
/// FIFO describes this immutable value; it is not a permanent assertion about later host mutations.
/// Ordinary shared and per-edge constants can be evaluated directly without creating this profile.
/// </remarks>
public sealed class GraphDurationProfile
{
    private readonly GraphTimePolicy _policy;
    private readonly GraphPreparedDurationSection[] _sections;

    /// <summary>Takes exclusive ownership of an already canonical prepared array.</summary>
    private GraphDurationProfile(
        GraphPreparedDurationSection[] sections,
        GraphTimePolicy policy,
        bool isFifo
    )
    {
        _sections = sections;
        _policy = policy;
        IsFifo = isFifo;
    }

    /// <summary>Gets the empty exact-tick profile, covering availability with no representable departure.</summary>
    public static GraphDurationProfile Empty { get; } = new([], GraphTimePolicy.Ticks, true);

    /// <summary>Borrows immutable ordinary sections synchronously; never retain the span across await.</summary>
    internal ReadOnlySpan<GraphPreparedDurationSection> PreparedSections => _sections;

    /// <summary>Gets the number of canonical sections containing at least one representable departure tick.</summary>
    public int Count => _sections.Length;

    /// <summary>Gets the proved FIFO classification across all defined departures, including domain gaps.</summary>
    public bool IsFifo { get; }

    /// <summary>Normalizes and validates constant or affine sections into an independently owned profile.</summary>
    /// <param name="sections">The caller-owned raw section sequence; no interpolation is inferred.</param>
    /// <param name="policy">The time input and stored-field precision policy; omission preserves all ticks.</param>
    /// <param name="requireFifo">Whether creation must reject a profile whose effective arrivals are not FIFO.</param>
    /// <returns>The immutable prepared profile.</returns>
    /// <exception cref="GraphTimeException">A raw window or stored time field violates the time policy.</exception>
    /// <exception cref="GraphDurationException">
    /// Sections, durations, overlaps or the requested FIFO guarantee are invalid.
    /// </exception>
    public static GraphDurationProfile Create(
        ReadOnlySpan<GraphDurationSection> sections,
        GraphTimePolicy? policy = null,
        bool requireFifo = false
    )
    {
        var effectivePolicy = policy ?? GraphTimePolicy.Ticks;
        var prepared = GraphDurationPreparation.Prepare(sections, effectivePolicy);
        var isFifo = GraphDurationFifo.IsFifo(prepared);

        if (requireFifo && !isFifo)
        {
            throw new GraphDurationException(GraphDurationFailureReason.NonFifo);
        }

        if (prepared.Length == 0
            && ReferenceEquals(effectivePolicy, GraphTimePolicy.Ticks))
        {
            return Empty;
        }

        return new GraphDurationProfile(prepared, effectivePolicy, isFifo);
    }

    /// <summary>Gets a normalized canonical domain while preserving its retained true infinity bounds.</summary>
    /// <param name="index">The zero-based canonical section index.</param>
    /// <returns>The selected normalized half-open domain.</returns>
    public GraphTimeWindow GetWindow(
        int index
    ) => _sections[index].Window;

    /// <summary>Evaluates the actual departure and projects its once-ceiled duration exactly to TimeSpan.</summary>
    /// <param name="departure">The input departure, interpreted without reducing its request ticks.</param>
    /// <returns>The exact effective native duration, including zero.</returns>
    /// <exception cref="GraphDurationException">
    /// The departure is undefined or its exact result is not representable.
    /// </exception>
    /// <exception cref="GraphTimeException">The configured input converter does not return UTC.</exception>
    public TimeSpan GetDuration(
        DateTime departure
    ) => GraphDurationArithmetic.Project(
        GetExactDurationTicks(
            _policy.ToUtc(departure)
                .Ticks));

    /// <summary>Requires a stronger FIFO guarantee without changing or copying this immutable profile.</summary>
    /// <returns>This profile after its already-computed proof is checked.</returns>
    /// <exception cref="GraphDurationException">Effective arrival decreases between defined departures.</exception>
    public GraphDurationProfile RequireFifo()
    {
        if (!IsFifo)
        {
            throw new GraphDurationException(GraphDurationFailureReason.NonFifo);
        }

        return this;
    }

    /// <summary>Requires a defined duration at every available representable departure.</summary>
    /// <param name="availability">The canonical availability belonging to the same qualified edge state.</param>
    /// <returns>This profile when all available departures are covered.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="availability" /> is null.</exception>
    /// <exception cref="GraphDurationException">Some available departure has no defined duration.</exception>
    public GraphDurationProfile RequireCoverage(
        GraphWindowSet availability
    )
    {
        ArgumentNullException.ThrowIfNull(availability);

        if (!GraphDurationCoverage.IsCovered(_sections, availability))
        {
            throw new GraphDurationException(GraphDurationFailureReason.MissingDuration);
        }

        return this;
    }

    /// <summary>Gets an exact once-ceiled value for journey arithmetic without premature native projection.</summary>
    internal Int128 GetExactDurationTicks(
        long departureTicks
    )
    {
        var lower = 0;
        var upper = _sections.Length - 1;

        while (lower <= upper)
        {
            var middle = lower + (upper - lower) / 2;
            ref readonly var section = ref _sections[middle];

            if (departureTicks < section.Range.StartInclusive)
            {
                upper = middle - 1;
            }
            else if (departureTicks >= section.Range.EndExclusive)
            {
                lower = middle + 1;
            }
            else
            {
                return GraphDurationArithmetic.EvaluateTicks(in section.Function, departureTicks);
            }
        }

        throw new GraphDurationException(GraphDurationFailureReason.MissingDuration);
    }
}
