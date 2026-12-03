namespace Doka.EntityFrameworkCore.Graph.Tooling.Tests;

/// <summary>Reads the summaries of one BenchmarkDotNet call that ran several prepared workloads.</summary>
internal static class BenchmarkSmokeResults
{
    /// <summary>Names every prepared workload that lacks a complete, successful result for each of its cases.</summary>
    /// <param name="prepared">The runs handed to BenchmarkDotNet; each holds at least one case.</param>
    /// <param name="summaries">The summaries BenchmarkDotNet returned for them.</param>
    /// <returns>One line per incomplete workload; empty when every case of every workload succeeded.</returns>
    internal static List<string> Incomplete(
        BenchmarkRunInfo[] prepared,
        Summary[] summaries
    )
    {
        List<string> incomplete = [];

        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < prepared.Length; index++)
        {
            var run = prepared[index];
            var expected = run.BenchmarksCases.Length;

            // WHY: A summary belongs to a run by its cases, not by its position: several runs can share one type
            // and differ only in their filters.
            var reports = summaries
                .SelectMany(summary => summary.Reports)
                .Where(report => run.BenchmarksCases.Contains(report.BenchmarkCase))
                .ToArray();

            var invalid = summaries.Any(summary =>
                summary.HasCriticalValidationErrors
                && summary.BenchmarksCases.Any(run.BenchmarksCases.Contains));

            if (expected == 0
                || invalid
                || reports.Length != expected
                || reports.Any(report =>
                    !report.Success
                    || report.ResultStatistics is null
                    || report.GetResultRuns()
                        .Count
                    == 0))
            {
                incomplete.Add(
                    run.Type.FullName
                    + ": "
                    + reports
                        .Count(report => report.Success)
                        .ToString(CultureInfo.InvariantCulture)
                    + " of "
                    + expected.ToString(CultureInfo.InvariantCulture)
                    + " cases succeeded");
            }
        }

        return incomplete;
    }
}
