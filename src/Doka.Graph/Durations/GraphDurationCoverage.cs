namespace Doka.Graph;

/// <summary>Checks availability coverage without allocating a separate interval subtraction result.</summary>
internal static class GraphDurationCoverage
{
    /// <summary>Checks only representable available departures; gaps outside availability are harmless.</summary>
    internal static bool IsCovered(
        ReadOnlySpan<GraphPreparedDurationSection> sections,
        GraphWindowSet availability
    )
    {
        var sectionIndex = 0;

        foreach (var window in availability.Windows)
        {
            var range = GraphTickRange.FromWindow(window);
            var position = range.StartInclusive;

            while (position < range.EndExclusive)
            {
                while (sectionIndex < sections.Length
                    && sections[sectionIndex].Range.EndExclusive <= position)
                {
                    sectionIndex++;
                }

                if (sectionIndex == sections.Length
                    || sections[sectionIndex].Range.StartInclusive > position)
                {
                    return false;
                }

                position = Math.Min(range.EndExclusive, sections[sectionIndex].Range.EndExclusive);
            }
        }

        return true;
    }
}
