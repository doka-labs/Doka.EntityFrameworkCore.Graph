namespace Doka.Graph.Tests;

/// <summary>Supplies raw fixtures and independent rationals without production normalization helpers.</summary>
internal static class GraphDurationTestFixtures
{
    internal static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    internal static GraphTimeWindow Window(
        long start,
        long end
    ) => new(Utc(start), Utc(end));

    internal static GraphDurationSection.Constant Constant(
        long start,
        long end,
        long duration
    ) => new(Window(start, end), TimeSpan.FromTicks(duration));

    internal static GraphDurationSection.Affine Affine(
        long start,
        long end,
        long basis,
        long origin,
        long change,
        long elapsed
    ) => new(Window(start, end), TimeSpan.FromTicks(basis), Utc(origin), change, elapsed);

    internal static BigInteger Numerator(
        long basis,
        long origin,
        long change,
        long elapsed,
        long departure
    ) => (BigInteger)basis * elapsed + change * ((BigInteger)departure - origin);

    internal static BigInteger Ceiling(
        BigInteger numerator,
        long denominator
    )
    {
        var quotient = BigInteger.DivRem(numerator, denominator, out var remainder);

        return quotient
            + (remainder.IsZero
                ? BigInteger.Zero
                : BigInteger.One);
    }

    internal static GraphDurationSection[] ProfileSections(
        int mask,
        int width
    )
    {
        var sections = new List<GraphDurationSection>();

        for (var tick = 0; tick < width; tick++)
        {
            if ((mask & (1 << tick)) != 0)
            {
                sections.Add(Constant(tick, tick + 1, 1));
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return sections.ToArray();
    }

    internal static GraphWindowSet Availability(
        int mask,
        int width
    )
    {
        var windows = new List<GraphTimeWindow>();

        for (var tick = 0; tick < width; tick++)
        {
            if ((mask & (1 << tick)) != 0)
            {
                windows.Add(Window(tick, tick + 1));
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return GraphWindowSet.Create(windows.ToArray());
    }
}
