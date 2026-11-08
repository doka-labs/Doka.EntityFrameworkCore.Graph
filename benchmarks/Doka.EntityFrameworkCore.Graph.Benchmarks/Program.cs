namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Delegates isolated runtime and allocation measurement to BenchmarkDotNet.</summary>
public static class Program
{
    /// <summary>Lists available workloads by default, or runs explicitly selected BenchmarkDotNet arguments.</summary>
    /// <param name="args">Ordinary BDN arguments; --smoke selects one declared input tuple per actual method.</param>
    /// <returns>Nonzero when requested measurements fail validation/execution or produce no report.</returns>
    public static int Main(
        string[] args
    )
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        var representative = args.Contains("--smoke", StringComparer.Ordinal);
        var suppliedArguments = args
            .Where(argument => argument != "--smoke")
            .ToArray();

        var arguments = suppliedArguments.Length == 0
            ? ["--list", "flat"]
            : suppliedArguments;

        var summaries = BenchmarkSwitcher
            .FromAssembly(typeof(Program).Assembly)
            .Run(
                arguments,
                representative
                    ? BenchmarkSmokeSelection.Configuration()
                    : null);

        // WHY: BenchmarkSwitcher returns completed summary arrays; this pass validates the existing results.
        // ReSharper disable once PossibleMultipleEnumeration
        if (summaries.Any(summary => summary.HasCriticalValidationErrors
            || summary.Reports.Any(report => !report.Success
                || report.ResultStatistics is null
                || !report
                    .GetResultRuns()
                    .Any())))
        {
            return 1;
        }

        var discovery = suppliedArguments.Length == 0
            || suppliedArguments.Any(argument => argument is "--list" or "--help" or "-h" or "--info");

        // WHY: The same completed summary arrays can be inspected again to distinguish an empty measurement run.
        // ReSharper disable once PossibleMultipleEnumeration
        return discovery || summaries.Any(summary => summary.Reports.Length > 0)
            ? 0
            : 2;
    }
}
