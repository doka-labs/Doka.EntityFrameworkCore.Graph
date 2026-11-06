namespace Doka.Graph;

/// <summary>Proves FIFO for the effective discrete arrival function, including comparisons across gaps.</summary>
internal static class GraphDurationFifo
{
    /// <summary>Checks every canonical section by exact monotonicity and adjoining defined endpoint arrivals.</summary>
    internal static bool IsFifo(
        ReadOnlySpan<GraphPreparedDurationSection> sections
    )
    {
        Int128? previousLast = null;

        foreach (ref readonly var section in sections)
        {
            var first = GraphDurationArithmetic.ArrivalTicks(in section.Function, section.Range.StartInclusive);
            var last = GraphDurationArithmetic.ArrivalTicks(in section.Function, section.Range.EndExclusive - 1);
            var arrivalSlope = (Int128)section.Function.ChangeTicks + section.Function.ElapsedTicks;

            // WHY: A decreasing raw arrival can still become constant after the single tick ceiling.
            // A nonincreasing sequence is FIFO exactly when its first and last effective values agree.
            if (arrivalSlope < 0
                && first != last)
            {
                return false;
            }

            if (previousLast is { } previous
                && previous > first)
            {
                return false;
            }

            previousLast = last;
        }

        return true;
    }
}
