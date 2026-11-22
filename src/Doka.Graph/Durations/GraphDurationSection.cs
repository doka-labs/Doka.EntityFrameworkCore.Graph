namespace Doka.Graph;

/// <summary>Defines a raw duration function on an explicit half-open UTC departure domain.</summary>
/// <param name="Window">The raw domain; omitted endpoints retain their genuine infinities.</param>
/// <remarks>
/// Profile preparation interprets stored time fields and validates every section before combining it.
/// </remarks>
[PublicAPI]
public abstract record GraphDurationSection(
    GraphTimeWindow Window
)
{
    /// <summary>Defines one nonnegative elapsed duration throughout its departure domain.</summary>
    /// <param name="Window">The raw half-open departure domain.</param>
    /// <param name="Duration">The fixed elapsed duration, including zero.</param>
    [PublicAPI]
    public sealed record Constant(
        GraphTimeWindow Window,
        TimeSpan Duration
    ) : GraphDurationSection(Window);

    /// <summary>Defines a rational affine duration without implicit interpolation or intermediate rounding.</summary>
    /// <param name="Window">The raw half-open departure domain.</param>
    /// <param name="BaseDuration">The reference value at OriginUtc, which need not belong to the domain.</param>
    /// <param name="OriginUtc">The stored reference instant interpreted by the profile's time policy.</param>
    /// <param name="ChangeTicks">The signed duration-tick change per ElapsedTicks departure ticks.</param>
    /// <param name="ElapsedTicks">The strictly positive departure-tick denominator.</param>
    /// <remarks>
    /// The defined raw function must be nonnegative. A negative reference value outside its domain
    /// is permitted. Each actual evaluation is rounded upward exactly once to a complete .NET tick.
    /// </remarks>
    [PublicAPI]
    public sealed record Affine(
        GraphTimeWindow Window,
        TimeSpan BaseDuration,
        DateTime OriginUtc,
        long ChangeTicks,
        long ElapsedTicks
    ) : GraphDurationSection(Window);
}
