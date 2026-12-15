using ChildProcess = System.Diagnostics.Process;
using ChildProcessStart = System.Diagnostics.ProcessStartInfo;
using NativeContainerBuilder = DotNet.Testcontainers.Builders.ContainerBuilder;
using XmlDocument = System.Xml.Linq.XDocument;

namespace Doka.Graph.Testing.Containers;

/// <summary>Uses the existing xUnit executable to isolate one real startup's process-global client cache.</summary>
internal static class GraphDockerStartupProcess
{
    internal const string FiniteClientFailure = "The actual startup retained a finite Docker request timeout.";

    private const string ChildMethodVariable = "DOKA_GRAPH_STARTUP_PROBE_METHOD";

    /// <summary>Runs one fact in a fresh child, or exercises its actual startup inside that child.</summary>
    internal static async Task<(int ExitCode, string Output)> RunAsync(
        Type testType,
        string methodName,
        bool earlyBuilder,
        Func<CancellationToken, Task> startup,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var method = testType.FullName + "." + methodName;
        var childMethod = Environment.GetEnvironmentVariable(ChildMethodVariable);

        if (childMethod is not null)
        {
            Assert.Equal(method, childMethod);
            GraphDockerClientObservation.RequireEmptyCache();

            if (earlyBuilder)
            {
                // WHY: Construction alone poisons the cache. The real owner must still run afterward;
                // an isolated adapter test could never detect this retained native default.
                _ = new NativeContainerBuilder("mariadb:12.3.3");
            }

            await startup(cancellationToken);
            Assert.True(
                GraphDockerClientObservation.ReadSingleClientTimeout() == Timeout.InfiniteTimeSpan,
                FiniteClientFailure);

            return (0, string.Empty);
        }

        return await RunChildAsync(testType, methodName, method, cancellationToken);
    }

    /// <summary>Requires a completed case, never a skip or not-run record with a successful process exit.</summary>
    internal static void RequireExecutedResult(
        string? outcome,
        int exitCode
    ) => Assert.Equal(
        exitCode == 0
            ? "Pass"
            : "Fail",
        outcome);

    private static async Task<(int ExitCode, string Output)> RunChildAsync(
        Type testType,
        string methodName,
        string method,
        CancellationToken cancellationToken
    )
    {
        var report = Path.Combine(
            Path.GetTempPath(),
            "graph-startup-"
            + Guid
                .NewGuid()
                .ToString("N")
            + ".xml");

        var start = new ChildProcessStart("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        start.ArgumentList.Add(testType.Assembly.Location);
        start.ArgumentList.Add("-noLogo");
        start.ArgumentList.Add("-noColor");

        // WHY: The fresh process does not inherit the parent's explicit-test selection.
        start.ArgumentList.Add("-explicit");
        start.ArgumentList.Add("on");
        start.ArgumentList.Add("-method");
        start.ArgumentList.Add(method);
        start.ArgumentList.Add("-result-xml");
        start.ArgumentList.Add(report);
        start.Environment[ChildMethodVariable] = method;

        // WHY: Samples must exercise their container branch even when the caller normally uses an external DB.
        start.Environment.Remove("DOKA_GRAPH_SAMPLE_CONNECTION");

        using var child = ChildProcess.Start(start)
            ?? throw new InvalidOperationException("The isolated startup test process did not start.");

        // WHY: Output draining owns already started I/O independently of forward cancellation.
        var stdout = child.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = child.StandardError.ReadToEndAsync(CancellationToken.None);
        Exception? failure = null;
        (int ExitCode, string Output) result = default;

        try
        {
            await child.WaitForExitAsync(cancellationToken);
            var output = await stdout + await stderr;
            var document = XmlDocument.Load(report);
            var test = Assert.Single(document.Descendants(), element => element.Name.LocalName == "test");
            Assert.Equal(testType.FullName, (string?)test.Attribute("type"));
            Assert.Equal(methodName, (string?)test.Attribute("method"));
            RequireExecutedResult((string?)test.Attribute("result"), child.ExitCode);

            // WHY: A zero-case or incorrectly selected child must never count as a successful startup probe.
            result = (child.ExitCode, output + document);
        }
        catch (Exception error)
        {
            failure = error;
        }

        try
        {
            await DrainAsync(child, stdout, stderr, report);
        }
        catch (Exception cleanup) when (failure is not null)
        {
            throw new AggregateException(
                "Startup observation and owned process cleanup both failed.",
                failure,
                cleanup);
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Throw(failure);
        }

        return result;
    }

    /// <summary>Reaps the owned process and its output independently of a canceled test operation.</summary>
    private static async Task DrainAsync(
        ChildProcess child,
        Task<string> stdout,
        Task<string> stderr,
        string report
    )
    {
        List<Exception> failures = [];

        try
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
            }
        }
        catch (Exception error)
        {
            failures.Add(error);
        }

        try
        {
            await child.WaitForExitAsync(CancellationToken.None);
        }
        catch (Exception error)
        {
            failures.Add(error);
        }

        try
        {
            await Task.WhenAll(stdout, stderr);
        }
        catch (Exception error)
        {
            failures.Add(error);
        }

        try
        {
            File.Delete(report);
        }
        catch (Exception error)
        {
            failures.Add(error);
        }

        if (failures.Count != 0)
        {
            throw new AggregateException("Owned startup process cleanup failed.", failures);
        }
    }
}
