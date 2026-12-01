namespace Doka.Graph.Tests;

public sealed partial class UtcPeriodCursorTests
{
    public static IEnumerable<TheoryDataRow<int, int, int, int, int, int>> FiniteCases()
    {
        for (var start = 0; start < 3; start++)
        {
            for (var width = 1; width <= 3; width++)
            {
                for (var period = 1; period <= 4; period++)
                {
                    for (var count = 1; count <= 3; count++)
                    {
                        foreach (var lastStart in new[] { -1, 0, 5 })
                        {
                            foreach (var hardEnd in new[] { -1, 3, 8 })
                            {
                                yield return new TheoryDataRow<int, int, int, int, int, int>(
                                    start,
                                    width,
                                    period,
                                    count,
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
