namespace Doka.Graph.Tests;

public sealed partial class GraphDurationContributionTests
{
    public static IEnumerable<TheoryDataRow<int, int, int, int, int, int, int>> FiniteCases()
    {
        for (var start = 0; start <= 1; start++)
        {
            for (var width = 1; width <= 3; width++)
            {
                for (var period = 1; period <= 4; period++)
                {
                    for (var count = 1; count <= 3; count++)
                    {
                        for (var slope = 0; slope <= 1; slope++)
                        {
                            foreach (var lastStart in new[] { -1, 2 })
                            {
                                foreach (var hardEnd in new[] { -1, 4 })
                                {
                                    yield return new TheoryDataRow<int, int, int, int, int, int, int>(
                                        start,
                                        width,
                                        period,
                                        count,
                                        slope,
                                        lastStart,
                                        hardEnd);
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    internal static DateTime Utc(
        long value
    ) => new(value, DateTimeKind.Utc);

    internal static PreparedGraphRecurrence Rule(
        long? start,
        long? end,
        long period,
        long? count = null,
        long? lastStart = null,
        long? hardEnd = null
    ) => GraphRecurrencePreparation.Prepare(
        GraphRecurrenceTestFixtures.Rule(
            start,
            end,
            period,
            count,
            lastStart,
            hardEnd));

    internal static GraphRecurringDurationTemplate Template(
        params GraphDurationSection[] sections
    ) => GraphRecurringDurationTemplate.Create(sections, Utc(0));
}
